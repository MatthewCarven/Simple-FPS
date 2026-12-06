using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Movement;

/// <summary>
/// Flying rounds and blasts (5b). A gun that fires rounds launches one from the shooter's eye along
/// their aim; every tick, after the players move, each round flies on and stops at the first wall,
/// door, lift or body in its way. A round that blasts hurts and shoves everyone in reach, less
/// with distance, the shooter included, as long as nothing solid stands between.
/// </summary>
public sealed partial class Simulation
{
    /// <summary>A round that has hit nothing in this long goes away by itself.</summary>
    public const int RoundLifeTicks = GameInfo.TickRate * 10;

    /// <summary>A blast looks for bodies from this far off the surface it went off against, so that surface doesn't hide them.</summary>
    public const float BlastLift = 1f;

    /// <summary>A blast checks a body's corners drawn in this far, so grazing the wall a body leans on doesn't count as reaching it.</summary>
    private const float BlastCornerInset = 1f;

    private const float TickSeconds = 1f / GameInfo.TickRate;

    private readonly List<Round> _rounds = [];
    private readonly List<Impact> _impacts = [];
    private readonly Dictionary<string, Stack<int>> _spareLoops = new(StringComparer.Ordinal);
    private int _lastRound;

    /// <summary>Every round in flight, oldest first, as the last tick left them.</summary>
    public IReadOnlyList<Round> Rounds => _rounds;

    /// <summary>Where rounds stopped since the last tick began, and whether each went off.</summary>
    public IReadOnlyList<Impact> Impacts => _impacts;

    /// <summary>A round from the shooter's eye along their aim, at its gun's own speed. It flies its first tick's way in this same tick.</summary>
    private void Launch(int shooter, in PlayerState s, Gun gun, in MoveCommand cmd)
    {
        Vector3 eye = s.Position + (Vector3.UnitZ * s.EyeHeight);
        _rounds.Add(new Round
        {
            Id = ++_lastRound,
            Gun = gun.Index,
            Shooter = shooter,
            Position = eye,
            From = eye,
            Velocity = cmd.Look * gun.Speed,
            Loop = gun.FlySound is { } fly ? TakeLoop(fly, eye) : -1,
        });
    }

    /// <summary>Every round flies a tick on, in the order fired. Those that stop or run out of time are taken away.</summary>
    private void MoveRounds()
    {
        int kept = 0;
        for (int i = 0; i < _rounds.Count; i++)
        {
            Round round = _rounds[i];
            if (Fly(ref round))
            {
                _rounds[kept++] = round;
            }
            else if (round.Loop >= 0)
            {
                GiveBackLoop(Arsenal.Guns[round.Gun].FlySound!, round.Loop);
            }
        }

        _rounds.RemoveRange(kept, _rounds.Count - kept);
    }

    /// <summary>
    /// One tick of a round's flight. It stops at the nearest of the world, its moving things and
    /// every body but its shooter's (the dead too, as instant hits do). Into the sky, it's simply
    /// gone. Returns whether it flies on.
    /// </summary>
    private bool Fly(ref Round round)
    {
        Gun gun = Arsenal.Guns[round.Gun];
        round.Ticks++;
        Vector3 from = round.Position;
        Vector3 step = round.Velocity * TickSeconds;
        float length = step.Length();
        if (length > 1e-4f)
        {
            Vector3 line = step / length;
            TraceResult wall = _shotWorld.TraceLine(from, from + step, ShotSolid);
            float reach = wall.Fraction * length;
            int target = NearestBody(round.Shooter, from, line, ref reach, out Vector3 face);
            if (target >= 0)
            {
                Stop(round, gun, from + (line * reach), face, target, hitWall: false, default, 0);
                return false;
            }

            if (wall.Hit)
            {
                if ((wall.Surface & SurfaceFlags.Sky) == 0)
                {
                    Stop(round, gun, wall.End, wall.Normal, -1, hitWall: true, wall.Surface, wall.Model);
                }

                return false;
            }

            round.Position = from + step;
        }

        if (round.Loop >= 0)
        {
            Sounds.MoveLoop(round.Loop, round.Position);
        }

        return round.Ticks < RoundLifeTicks;
    }

    /// <summary>The nearest body a line meets within reach, other than the shooter's, or -1. Shortens the reach to it.</summary>
    private int NearestBody(int shooter, Vector3 from, Vector3 line, ref float reach, out Vector3 face)
    {
        int nearest = -1;
        face = default;
        for (int j = 0; j < _players.Count; j++)
        {
            PlayerState other = _players[j];
            if (j != shooter && LineBox.Meets(from, line, reach, other.Position + other.Mins, other.Position + other.Maxs, out float distance, out Vector3 normal))
            {
                reach = distance;
                nearest = j;
                face = normal;
            }
        }

        return nearest;
    }

    /// <summary>
    /// A round stops: whoever it struck takes its hit, and a round that blasts goes off, sparing the
    /// one it struck, who has had the worst of it already.
    /// </summary>
    private void Stop(in Round round, Gun gun, Vector3 at, Vector3 normal, int target, bool hitWall, SurfaceFlags surface, int model)
    {
        Vector3 way = round.Velocity.LengthSquared() > 1e-6f ? Vector3.Normalize(round.Velocity) : -normal;
        if (target >= 0)
        {
            Hurt(target, new Damage(gun.Damage, way, gun.Push, DamageCause.Gun, round.Shooter, at, gun.Index));
        }

        if (gun.Blasts)
        {
            Explode(round.Shooter, gun, at, normal, target, way);
            if (gun.BlastSounds.Count > 0)
            {
                Sounds.Play(new SoundEvent(PickSound(gun.BlastSounds), at));
            }
        }

        _impacts.Add(new Impact(round.Id, round.Shooter, gun.Index, at, normal, target, hitWall, surface, model, gun.Blasts));
    }

    /// <summary>
    /// A blast at <paramref name="at"/>: everyone whose middle is within its reach, and whom nothing
    /// solid hides from it, is hurt and shoved straight away from it, less with distance. That's
    /// the shooter too, whose own blasts <see cref="Hurt"/> softens. A blast under your feet throws
    /// you up, which is all a blast jump is.
    /// </summary>
    private void Explode(int shooter, Gun gun, Vector3 at, Vector3 normal, int struck, Vector3 way)
    {
        Vector3 from = at + (normal * BlastLift);
        for (int j = 0; j < _players.Count; j++)
        {
            if (j == struck)
            {
                continue;
            }

            PlayerState body = _players[j];
            Vector3 min = body.Position + body.Mins;
            Vector3 max = body.Position + body.Maxs;
            Vector3 middle = (min + max) * 0.5f;
            float share = BlastFalloff.Share(gun.BlastRadius, Vector3.Distance(at, middle));
            if (share <= 0f || !BlastReaches(from, min, max))
            {
                continue;
            }

            Vector3 away = middle - at;
            Vector3 push = away.LengthSquared() > 1e-6f ? Vector3.Normalize(away) : way;
            Hurt(j, new Damage(gun.BlastDamage * share, push, gun.BlastPush * share, DamageCause.Blast, shooter, Vector3.Clamp(at, min, max), gun.Index));
        }
    }

    /// <summary>Whether a blast has a clear line to some part of a body: its middle, or one of its corners.</summary>
    private bool BlastReaches(Vector3 from, Vector3 min, Vector3 max)
    {
        if (Clear(from, (min + max) * 0.5f))
        {
            return true;
        }

        Vector3 low = min + new Vector3(BlastCornerInset);
        Vector3 high = max - new Vector3(BlastCornerInset);
        for (int corner = 0; corner < 8; corner++)
        {
            var at = new Vector3((corner & 1) == 0 ? low.X : high.X, (corner & 2) == 0 ? low.Y : high.Y, (corner & 4) == 0 ? low.Z : high.Z);
            if (Clear(from, at))
            {
                return true;
            }
        }

        return false;
    }

    private bool Clear(Vector3 from, Vector3 to) => !_shotWorld.TraceLine(from, to, ShotSolid).Hit;

    /// <summary>One of a gun's sounds, picked by the simulation's dice when there are several.</summary>
    private string PickSound(IReadOnlyList<string> sounds) => sounds.Count == 1 ? sounds[0] : sounds[(int)(Next() % (uint)sounds.Count)];

    /// <summary>A loop for a round to carry, reusing one an earlier round has finished with.</summary>
    private int TakeLoop(string sound, Vector3 at)
    {
        if (_spareLoops.TryGetValue(sound, out Stack<int>? spare) && spare.Count > 0)
        {
            int loop = spare.Pop();
            Sounds.MoveLoop(loop, at);
            Sounds.SetLoop(loop, true);
            return loop;
        }

        return Sounds.AddLoop(sound, at, on: true);
    }

    private void GiveBackLoop(string sound, int loop)
    {
        Sounds.SetLoop(loop, false);
        if (!_spareLoops.TryGetValue(sound, out Stack<int>? spare))
        {
            spare = new Stack<int>();
            _spareLoops[sound] = spare;
        }

        spare.Push(loop);
    }
}
