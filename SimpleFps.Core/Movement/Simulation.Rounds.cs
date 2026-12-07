using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Movement;

/// <summary>
/// Flying rounds and blasts (5b). A gun that fires rounds launches one from the shooter's eye along
/// their aim; every tick, after the players move, each round flies on. Bolts, rockets and the big
/// blast's ball fly straight and stop at the first wall, door, lift or body in their way. Grenades
/// fall, bounce off the world and go off when their fuse runs out, or at once against anyone living
/// but their shooter. A round that blasts hurts and shoves everyone in reach, less with distance,
/// the shooter included, as long as nothing solid stands between. The big blast's ball also drains
/// everyone it can see nearby as it flies, and flashes everyone it can see as it bursts.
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

    /// <summary>A grenade is a box this far each way from its middle, which the game draws as a ball this size.</summary>
    public const float GrenadeRadius = 3f;

    /// <summary>A grenade coming back off a floor slower than this stops bouncing and rolls.</summary>
    private const float LandingSpeed = 40f;

    /// <summary>A grenade striking the world faster than this makes its bounce sound.</summary>
    private const float BounceSoundSpeed = 60f;

    /// <summary>The share of its speed along a wall or floor a grenade keeps each time it bounces.</summary>
    private const float BounceRoll = 0.8f;

    /// <summary>How fast a rolling grenade slows, in units a second, each second.</summary>
    private const float RollSlowing = 600f;

    /// <summary>A surface facing up at least this much is a floor a grenade can roll on and rest.</summary>
    private const float FloorFacing = 0.7f;

    /// <summary>A grenade something has moved into, such as a lift rising under it, is lifted clear by up to this much, or it goes off.</summary>
    private const float FreeingLift = 16f;

    /// <summary>A grenade going off this near a floor below it scorches the floor.</summary>
    private const float ScorchReach = GrenadeRadius + 4f;

    /// <summary>The most times a grenade can strike something in one tick.</summary>
    private const int MostBumps = 4;

    /// <summary>The big blast's ball takes its drain in this many bites a second.</summary>
    public const int DrainBitesPerSecond = 5;

    private const int DrainBiteTicks = GameInfo.TickRate / DrainBitesPerSecond;

    private readonly List<Round> _rounds = [];
    private readonly List<Impact> _impacts = [];
    private readonly List<Tendril> _tendrils = [];
    private readonly Dictionary<string, Stack<int>> _spareLoops = new(StringComparer.Ordinal);
    private int _lastRound;

    /// <summary>Every round in flight, oldest first, as the last tick left them.</summary>
    public IReadOnlyList<Round> Rounds => _rounds;

    /// <summary>Where rounds stopped since the last tick began, and whether each went off.</summary>
    public IReadOnlyList<Impact> Impacts => _impacts;

    /// <summary>The big blast's reaches this tick: from each ball to everyone it's draining, and from each burst to everyone its flash struck.</summary>
    public IReadOnlyList<Tendril> Tendrils => _tendrils;

    /// <summary>
    /// A round from the shooter's eye along their aim, at its gun's own speed, a grenade's with its
    /// lob added straight up. It flies its first tick's way in this same tick.
    /// </summary>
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
            Velocity = (cmd.Look * gun.Speed) + (gun.Falls ? Vector3.UnitZ * gun.Lob : Vector3.Zero),
            Loop = gun.FlySound is { } fly ? TakeLoop(fly, eye) : -1,
        });
    }

    /// <summary>
    /// Every round flies a tick on, in the order fired, and one that drains drains from where it got
    /// to. Those that stop or run out of time are taken away.
    /// </summary>
    private void MoveRounds()
    {
        _tendrils.Clear();
        int kept = 0;
        for (int i = 0; i < _rounds.Count; i++)
        {
            Round round = _rounds[i];
            Gun gun = Arsenal.Guns[round.Gun];
            if (gun.Falls ? Tumble(ref round, gun) : Fly(ref round, gun))
            {
                if (gun.Drains)
                {
                    DrainAround(round, gun);
                }

                _rounds[kept++] = round;
            }
            else if (round.Loop >= 0)
            {
                GiveBackLoop(gun.FlySound!, round.Loop);
            }
        }

        _rounds.RemoveRange(kept, _rounds.Count - kept);
    }

    /// <summary>
    /// One tick of a straight round's flight. It stops at the nearest of the world, its moving things
    /// and every body but its shooter's (the dead too, as instant hits do). Into the sky, it's simply
    /// gone. Returns whether it flies on.
    /// </summary>
    private bool Fly(ref Round round, Gun gun)
    {
        round.Ticks++;
        Vector3 from = round.Position;
        Vector3 step = round.Velocity * TickSeconds;
        float length = step.Length();
        if (length > 1e-4f)
        {
            Vector3 line = step / length;
            TraceResult wall = _shotWorld.TraceLine(from, from + step, ShotSolid);
            float reach = wall.Fraction * length;
            int target = NearestBody(round.Shooter, from, line, ref reach, Vector3.Zero, livingOnly: false, out Vector3 face);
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

    /// <summary>
    /// One tick of a grenade's flight. It falls, bounces off the world and its moving things, rolls
    /// to rest on a floor, and goes off when its fuse runs out, or at once on touching anyone living
    /// but its shooter (Matthew, 2026-12-07). It passes through its shooter, so you can drop one at
    /// your feet, and through the dead. Into the sky, it's gone. Returns whether it flies on.
    /// </summary>
    private bool Tumble(ref Round round, Gun gun)
    {
        round.Ticks++;
        var half = new Vector3(GrenadeRadius);
        Vector3 at = round.Position;
        Vector3 velocity = round.Velocity - (Vector3.UnitZ * (Settings.Gravity * TickSeconds));
        float left = TickSeconds;
        bool rolled = false;
        for (int bump = 0; bump < MostBumps && left > 0f; bump++)
        {
            Vector3 step = velocity * left;
            float length = step.Length();
            if (length < 1e-4f)
            {
                break;
            }

            TraceResult hit = _shotWorld.Trace(at, at + step, -half, half, ShotSolid);
            if (hit.StartSolid)
            {
                // Something has moved into it. Lifted clear, it rides a lift up; with no room, it's crushed and goes off.
                TraceResult freed = _shotWorld.Trace(at + (Vector3.UnitZ * FreeingLift), at, -half, half, ShotSolid);
                if (freed.StartSolid)
                {
                    round.Velocity = velocity;
                    Stop(round, gun, at, Vector3.Zero, -1, hitWall: false, default, 0);
                    return false;
                }

                at = freed.End;
                velocity.Z = MathF.Max(velocity.Z, 0f);
                continue;
            }

            Vector3 line = step / length;
            float reach = hit.Fraction * length;
            int target = NearestBody(round.Shooter, at, line, ref reach, half, livingOnly: true, out Vector3 face);
            if (target >= 0)
            {
                round.Velocity = velocity;
                Stop(round, gun, at + (line * reach), face, target, hitWall: false, default, 0);
                return false;
            }

            at = hit.End;
            if (!hit.Hit)
            {
                break;
            }

            if ((hit.Surface & SurfaceFlags.Sky) != 0)
            {
                return false;
            }

            left *= 1f - hit.Fraction;
            float into = Vector3.Dot(velocity, hit.Normal);
            if (into >= 0f)
            {
                continue;
            }

            if (-into > BounceSoundSpeed && gun.WallSounds.Count > 0)
            {
                Sounds.Play(new SoundEvent(PickSound(gun.WallSounds), at, Volume: WallSoundVolume, Emitter: Vitals.Emitter(round.Shooter, SoundChannel.Impact)));
            }

            Vector3 across = velocity - (hit.Normal * into);
            float back = -into * gun.Bounce;
            if (hit.Normal.Z >= FloorFacing && back < LandingSpeed)
            {
                // Too slow to bounce off a floor: it rolls, slowing, and comes to rest.
                back = 0f;
                if (!rolled)
                {
                    rolled = true;
                    float speed = across.Length();
                    float slowing = RollSlowing * TickSeconds;
                    across = speed > slowing ? across * (1f - (slowing / speed)) : Vector3.Zero;
                }
            }
            else
            {
                across *= BounceRoll;
            }

            velocity = across + (hit.Normal * back);
        }

        round.Position = at;
        round.Velocity = velocity;
        if (round.Loop >= 0)
        {
            Sounds.MoveLoop(round.Loop, at);
        }

        if (round.Ticks < FuseTicks(gun))
        {
            return true;
        }

        // The fuse has run out: it goes off where it lies, scorching the floor under it.
        TraceResult under = _shotWorld.TraceLine(at, at - (Vector3.UnitZ * ScorchReach), ShotSolid);
        bool onFloor = under.Hit && (under.Surface & SurfaceFlags.Sky) == 0;
        Stop(round, gun, at, onFloor ? under.Normal : Vector3.Zero, -1, hitWall: onFloor, onFloor ? under.Surface : default, onFloor ? under.Model : 0);
        return false;
    }

    /// <summary>Ticks from firing a grenade until it goes off, counting the tick it was fired in.</summary>
    private static int FuseTicks(Gun gun) => Math.Max(1, (int)MathF.Round(gun.Fuse * GameInfo.TickRate));

    /// <summary>
    /// The nearest body a line meets within reach, other than the shooter's, or -1, with each body
    /// grown by <paramref name="grow"/> each way for a round with a size. Shortens the reach to it.
    /// </summary>
    private int NearestBody(int shooter, Vector3 from, Vector3 line, ref float reach, Vector3 grow, bool livingOnly, out Vector3 face)
    {
        int nearest = -1;
        face = default;
        for (int j = 0; j < _players.Count; j++)
        {
            PlayerState other = _players[j];
            if (j != shooter && !(livingOnly && other.Dead)
                && LineBox.Meets(from, line, reach, other.Position + other.Mins - grow, other.Position + other.Maxs + grow, out float distance, out Vector3 normal))
            {
                reach = distance;
                nearest = j;
                face = normal;
            }
        }

        return nearest;
    }

    /// <summary>
    /// The big blast's ball, flying, reaches out to everyone living but its shooter that it can see
    /// within its drain's reach, and five times a second bites a fifth of its drain a second out of
    /// each, however near (Matthew, 2026-12-07). Each reach is a tendril for the game to draw.
    /// </summary>
    private void DrainAround(in Round round, Gun gun)
    {
        bool bite = round.Ticks % DrainBiteTicks == 0;
        for (int j = 0; j < _players.Count; j++)
        {
            PlayerState body = _players[j];
            if (j == round.Shooter || body.Dead)
            {
                continue;
            }

            Vector3 min = body.Position + body.Mins;
            Vector3 max = body.Position + body.Maxs;
            if (Vector3.Distance(round.Position, (min + max) * 0.5f) > gun.DrainReach || !Sees(round.Position, min, max, out Vector3 seen))
            {
                continue;
            }

            _tendrils.Add(new Tendril(round.Id, gun.Index, j, round.Position, seen, Flash: false));
            if (bite)
            {
                Hurt(j, new Damage(gun.Drain / DrainBitesPerSecond, Vector3.Zero, 0f, DamageCause.Drain, round.Shooter, seen, gun.Index));
            }
        }
    }

    /// <summary>
    /// A round stops: whoever it struck takes its hit, and a round that blasts goes off, sparing the
    /// one it struck, who has had the worst of it already. One that doesn't blast and strikes the
    /// world makes its wall sound there. One that flashes flashes, after its blast.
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
        else if (hitWall && gun.WallSounds.Count > 0)
        {
            Sounds.Play(new SoundEvent(PickSound(gun.WallSounds), at, Volume: WallSoundVolume, Emitter: Vitals.Emitter(round.Shooter, SoundChannel.Impact)));
        }

        if (gun.Flashes)
        {
            Flash(round, gun, at, normal, target);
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
            if (share <= 0f || !Sees(from, min, max, out _))
            {
                continue;
            }

            Vector3 away = middle - at;
            Vector3 push = away.LengthSquared() > 1e-6f ? Vector3.Normalize(away) : way;
            Hurt(j, new Damage(gun.BlastDamage * share, push, gun.BlastPush * share, DamageCause.Blast, shooter, Vector3.Clamp(at, min, max), gun.Index));
        }
    }

    /// <summary>
    /// The big blast's flash as its ball bursts: everyone living it can see from the burst is hurt,
    /// less with distance, falling in a straight line to nothing at its reach, without a shove. Its
    /// shooter is spared, and so is whoever the ball struck, who has taken its hit (Matthew,
    /// 2026-12-07). Anyone who has spent a couple of seconds being drained in the ball's room hasn't
    /// the health left to live through it.
    /// </summary>
    private void Flash(in Round round, Gun gun, Vector3 at, Vector3 normal, int struck)
    {
        Vector3 from = at + (normal * BlastLift);
        for (int j = 0; j < _players.Count; j++)
        {
            PlayerState body = _players[j];
            if (j == round.Shooter || j == struck || body.Dead)
            {
                continue;
            }

            Vector3 min = body.Position + body.Mins;
            Vector3 max = body.Position + body.Maxs;
            float share = BlastFalloff.Share(gun.FlashReach, Vector3.Distance(at, (min + max) * 0.5f));
            if (share <= 0f || !Sees(from, min, max, out Vector3 seen))
            {
                continue;
            }

            _tendrils.Add(new Tendril(round.Id, gun.Index, j, from, seen, Flash: true));
            Hurt(j, new Damage(gun.FlashDamage * share, Vector3.Zero, 0f, DamageCause.Flash, round.Shooter, seen, gun.Index));
        }
    }

    /// <summary>
    /// Whether there's a clear line from <paramref name="from"/> to some part of a body, for a blast,
    /// the drain or the flash: its middle, or failing that one of its corners, which is the part seen.
    /// </summary>
    private bool Sees(Vector3 from, Vector3 min, Vector3 max, out Vector3 seen)
    {
        seen = (min + max) * 0.5f;
        if (Clear(from, seen))
        {
            return true;
        }

        Vector3 low = min + new Vector3(BlastCornerInset);
        Vector3 high = max - new Vector3(BlastCornerInset);
        for (int corner = 0; corner < 8; corner++)
        {
            seen = new Vector3((corner & 1) == 0 ? low.X : high.X, (corner & 2) == 0 ? low.Y : high.Y, (corner & 4) == 0 ? low.Z : high.Z);
            if (Clear(from, seen))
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
