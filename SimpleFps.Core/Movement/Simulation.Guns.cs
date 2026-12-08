using System.Numerics;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Movement;

/// <summary>
/// Guns: carrying them, changing them, ammo, and firing. A new kind of gun plugs in at
/// <see cref="Fire"/>, by its <see cref="GunBehaviour"/>; everything else here (the trigger, the
/// rate, ammo, changing guns, recoil) is shared by every gun.
/// </summary>
public sealed partial class Simulation
{
    /// <summary>A gun takes a quarter second to come up, once the last shot has recovered (Matthew, 2026-12-07).</summary>
    public const int RaiseTicks = GameInfo.TickRate / 4;

    /// <summary>With every gun out of ammo, the trigger clicks this often while held.</summary>
    public const int EmptyClickTicks = GameInfo.TickRate / 2;

    /// <summary>Shots striking the world are quieter than the guns that fired them.</summary>
    public const float WallSoundVolume = 0.6f;

    /// <summary>What instant hits stop at: walls, doors and glass, but not the clip brushes that only stop players, and not water.</summary>
    public const Contents ShotSolid = Contents.Solid | Contents.Window;

    private readonly List<ShotLine> _shots = [];
    private readonly List<WindUp> _windUps = [];
    private HitTally[] _tally = [];

    /// <summary>Every gun and kind of ammo, with the numbers each shot reads as it's fired.</summary>
    public Arsenal Arsenal { get; }

    /// <summary>Every line an instant hit traced since the last tick began, for tracers and hit marks.</summary>
    public IReadOnlyList<ShotLine> Shots => _shots;

    /// <summary>Ticks until a player's shot winding up goes, or 0 if they have none winding up.</summary>
    public int WindUpTicksLeft(int player)
    {
        foreach (WindUp windUp in _windUps)
        {
            if (windUp.Player == player && windUp.Spawns == _players[player].Spawns && !_players[player].Dead)
            {
                return windUp.TicksLeft;
            }
        }

        return 0;
    }

    /// <summary>Whether a gun can fire for this player now, ammo-wise: it never runs out, ammo is endless, or there's enough for a shot.</summary>
    public bool HasAmmo(in PlayerState s, Gun gun) =>
        gun.Ammo < 0 || Settings.EndlessAmmo || s.Ammo[gun.Ammo] >= gun.AmmoPerShot;

    /// <summary>
    /// Hands a player the guns everyone spawns with (Matthew, 2026-12-07: only the sidearm), each
    /// with the ammo it brings, and the lowest-numbered in their hand, ready. Pickups do the rest
    /// (5c). The panel's "Spawn with every gun" hands out every built gun and each kind of ammo at
    /// its starting amount instead, as everyone spawned before pickups.
    /// </summary>
    private void Arm(ref PlayerState s)
    {
        s.GunsHeld = 0;
        s.Ammo = default;
        bool everyGun = Pickups.SpawnWithEveryGun;
        for (int k = 0; k < Arsenal.Ammo.Count && everyGun; k++)
        {
            s.Ammo[k] = Arsenal.Ammo[k].Start;
        }

        Gun? first = null;
        foreach (Gun gun in everyGun ? Arsenal.Guns.Where(g => g.Ready) : SpawnGuns)
        {
            s.GunsHeld |= 1 << gun.Index;
            if (!everyGun && gun.Ammo >= 0)
            {
                AddAmmo(ref s, gun.Ammo, gun.PickupAmmo);
            }

            if (first is null || gun.Slot < first.Slot)
            {
                first = gun;
            }
        }

        s.Gun = first?.Index ?? -1;
        s.NextGun = -1;
        s.GunReady = 0f;
        s.RaiseTicks = 0;
        s.Spin = 0f;
        s.Spinning = false;
    }

    /// <summary>
    /// The trigger and the number keys, once a tick, before the player moves, so a shot's kick is
    /// felt in the same tick. A held trigger fires again as soon as the gun has recovered.
    /// </summary>
    private void UseGun(int i, ref PlayerState s, in MoveCommand cmd)
    {
        if (!cmd.Attack)
        {
            s.HoldFire = false;
        }

        AskForGun(i, ref s, cmd);
        bool windingUp = GoWhenWoundUp(i, ref s, cmd);

        // A change waits for the last shot to recover, and for one winding up to go, then the new gun takes a moment to come up.
        if (s.NextGun >= 0 && s.GunReady < 1f && !windingUp)
        {
            if (s.Spinning && s.Gun >= 0 && Arsenal.Guns[s.Gun].SpinDownSound is { } spinDown)
            {
                GunSound(i, s, spinDown, SoundChannel.GunSpin);
            }

            s.Spinning = false;
            s.Gun = s.NextGun;
            s.NextGun = -1;
            s.RaiseTicks = RaiseTicks;
            s.Spin = 0f;
        }

        bool raising = s.RaiseTicks > 0;
        if (raising)
        {
            s.RaiseTicks--;
        }

        Gun? held = s.Gun >= 0 ? Arsenal.Guns[s.Gun] : null;
        bool trigger = cmd.Attack && !s.HoldFire && !raising && !windingUp && held is not null;
        if (held is { Whirs: true })
        {
            // A spinning gun spins up while the trigger is held with ammo to fire, and down otherwise.
            // A gun that only whirs makes the same sounds, but its rate never changes.
            bool spinning = trigger && HasAmmo(s, held);
            if (spinning != s.Spinning && (spinning ? held.SpinUpSound : held.SpinDownSound) is { } sound)
            {
                GunSound(i, s, sound, SoundChannel.GunSpin);
            }

            s.Spinning = spinning;
            float seconds = spinning ? held.SpinUpSeconds : held.SpinDownSeconds;
            float step = seconds > 0f ? 1f / (seconds * GameInfo.TickRate) : 1f;
            s.Spin = Math.Clamp(s.Spin + (spinning ? step : -step), 0f, 1f);
        }

        // Ready means the next shot falls due within this tick; what's left of a tick carries over.
        if (trigger && s.GunReady < 1f)
        {
            Gun gun = held!;
            if (HasAmmo(s, gun))
            {
                if (gun.Ammo >= 0 && !Settings.EndlessAmmo)
                {
                    s.Ammo[gun.Ammo] -= gun.AmmoPerShot;
                }

                Fire(i, ref s, gun, cmd);
                s.GunReady += gun.TicksBetweenShotsAt(s.Spin);
            }
            else
            {
                // Out: a click, and the next gun up with ammo comes up. With none, it clicks on.
                Click(i, s, gun);
                int next = NextUsable(s, s.Gun, 1);
                if (next >= 0 && next != s.Gun)
                {
                    s.NextGun = next;
                }
                else
                {
                    s.GunReady = EmptyClickTicks;
                }
            }
        }

        s.GunReady = MathF.Max(s.GunReady - 1f, 0f);
    }

    /// <summary>
    /// A number key asks for the gun in its slot; the wheel for the next one along, either way,
    /// round and round. Both pass over guns out of ammo, but a number key for one you carry clicks,
    /// and the HUD says why (Matthew, 2026-12-07).
    /// </summary>
    private void AskForGun(int i, ref PlayerState s, in MoveCommand cmd)
    {
        int wanted = -1;
        if (cmd.Pick is >= 1 and <= Arsenal.Slots)
        {
            if (Arsenal.InSlot(cmd.Pick) is { } gun && Usable(s, gun))
            {
                wanted = gun.Index;
            }
            else if (Arsenal.InSlot(cmd.Pick) is { Ready: true } empty && s.Holds(empty.Index))
            {
                Click(i, s, empty);
            }
        }
        else if (cmd.Cycle != 0)
        {
            wanted = NextUsable(s, s.NextGun >= 0 ? s.NextGun : s.Gun, Math.Sign(cmd.Cycle));
        }

        if (wanted < 0)
        {
            return;
        }

        // Asking for the gun in hand calls off a change still waiting.
        s.NextGun = wanted == s.Gun ? -1 : wanted;
    }

    /// <summary>A gun can be changed to if it's built, carried and has ammo for a shot.</summary>
    private bool Usable(in PlayerState s, Gun gun) => gun.Ready && s.Holds(gun.Index) && HasAmmo(s, gun);

    /// <summary>
    /// The next usable gun after <paramref name="from"/> by slot, going up or down and round, or
    /// -1 if there's none. Coming all the way round to <paramref name="from"/> counts.
    /// </summary>
    private int NextUsable(in PlayerState s, int from, int way)
    {
        int slot = from >= 0 ? Arsenal.Guns[from].Slot : (way > 0 ? 0 : Arsenal.Slots + 1);
        for (int step = 1; step <= Arsenal.Slots; step++)
        {
            int next = ((slot - 1 + (way * step)) % Arsenal.Slots + Arsenal.Slots) % Arsenal.Slots + 1;
            if (Arsenal.InSlot(next) is { } gun && Usable(s, gun))
            {
                return gun.Index;
            }
        }

        return -1;
    }

    /// <summary>
    /// One shot, ammo already paid. A gun that winds up only starts winding up here, making its
    /// sound, and the shot goes by itself once it's wound up (<see cref="GoWhenWoundUp"/>). Every
    /// other gun's shot goes at once.
    /// </summary>
    private void Fire(int shooter, ref PlayerState s, Gun gun, in MoveCommand cmd)
    {
        if (gun.WindsUp)
        {
            _windUps.Add(new WindUp(shooter, s.Spawns, gun.Index, Math.Max(1, (int)MathF.Round(gun.WindUp * GameInfo.TickRate))));
            ShotSound(shooter, s, gun);
            return;
        }

        Loose(shooter, ref s, gun, cmd, sound: true);
    }

    /// <summary>
    /// A shot going. Each kind of gun fires its own way, then every gun kicks its shooter straight
    /// back along their aim (Matthew, 2026-12-07), so shooting down mid-air lifts you.
    /// </summary>
    private void Loose(int shooter, ref PlayerState s, Gun gun, in MoveCommand cmd, bool sound)
    {
        switch (gun.Behaviour)
        {
            case GunBehaviour.Instant:
                FireInstant(shooter, s, gun, cmd);
                break;

            case GunBehaviour.Bolt or GunBehaviour.Rocket or GunBehaviour.Grenade or GunBehaviour.Ball:
                Launch(shooter, s, gun, cmd);
                break;

            default:
                throw new InvalidOperationException($"{gun.Id} is marked ready, but nothing fires a {gun.Behaviour} yet.");
        }

        if (sound)
        {
            ShotSound(shooter, s, gun);
        }

        PlayerMove.AddKick(ref s, -cmd.Look, gun.Kick, Settings.RecoilTopSpeed);
        _events.Add(new GameEvent(GameEventKind.Fired, shooter, Point: s.Position + (Vector3.UnitZ * s.EyeHeight), Gun: gun.Index));
    }

    private void ShotSound(int shooter, in PlayerState s, Gun gun)
    {
        if (gun.Sounds.Count > 0)
        {
            GunSound(shooter, s, gun.Sounds.Count == 1 ? gun.Sounds[0] : gun.Sounds[(int)(Next() % (uint)gun.Sounds.Count)]);
        }
    }

    /// <summary>
    /// A player's shot winding up counts down, and goes once it's wound up, along wherever they aim
    /// then, whatever the trigger has done meanwhile: it can't be called off (Matthew, 2026-12-07).
    /// One whose shooter has died since is lost. Returns whether they're still winding up.
    /// </summary>
    private bool GoWhenWoundUp(int i, ref PlayerState s, in MoveCommand cmd)
    {
        for (int w = _windUps.Count - 1; w >= 0; w--)
        {
            WindUp windUp = _windUps[w];
            if (windUp.Player != i)
            {
                continue;
            }

            if (windUp.Spawns == s.Spawns && --windUp.TicksLeft > 0)
            {
                _windUps[w] = windUp;
                return true;
            }

            _windUps.RemoveAt(w);
            if (windUp.Spawns == s.Spawns)
            {
                Loose(i, ref s, Arsenal.Guns[windUp.Gun], cmd, sound: false);
            }
        }

        return false;
    }

    /// <summary>A gun with too little ammo for a shot: the click, and an event so the HUD can say so.</summary>
    private void Click(int player, in PlayerState s, Gun gun)
    {
        _events.Add(new GameEvent(GameEventKind.Empty, player, Gun: gun.Index));
        GunSound(player, s, Arsenal.EmptySound);
    }

    /// <summary>A sound from a player's gun, following them. Each channel cuts off its own last sound, so a fast gun's shots don't pile up.</summary>
    private void GunSound(int player, in PlayerState s, string sound, SoundChannel channel = SoundChannel.Gun) =>
        Sounds.Play(new SoundEvent(sound, s.Position, Emitter: Vitals.Emitter(player, channel), Player: player));

    /// <summary>
    /// Pellets or a bullet from the eye, each straying in an oval around the aim by the
    /// simulation's own dice, so a server and its clients agree. Each stops at the nearest wall,
    /// door or body, or for a gun that passes through people, goes on through every body to the
    /// wall. Everyone hit is hurt once for the whole shot, with every pellet's damage and push added
    /// up, so a shotgun blast is one cry and one damage number (Matthew, 2026-12-07).
    /// </summary>
    private void FireInstant(int shooter, in PlayerState s, Gun gun, in MoveCommand cmd)
    {
        Vector3 eye = s.Position + (Vector3.UnitZ * s.EyeHeight);
        Vector3 forward = cmd.Look;
        Vector3 right = cmd.FlatRight;
        Vector3 up = Vector3.Cross(right, forward);

        if (_tally.Length < _players.Count)
        {
            _tally = new HitTally[_players.Count];
        }

        Array.Clear(_tally);
        int first = _shots.Count;
        for (int p = 0; p < gun.Pellets; p++)
        {
            float turn = NextFraction();
            float @out = NextFraction();
            Vector3 line = InstantHit.Stray(forward, right, up, gun.SpreadWide, gun.SpreadHigh, turn, @out);
            _shots.Add(TraceShot(shooter, gun, eye, line));
        }

        // One strike sound a shot, where its first pellet met the world, but not the sky.
        for (int p = first; p < _shots.Count && gun.WallSounds.Count > 0; p++)
        {
            ShotLine struck = _shots[p];
            if (struck.HitWall && (struck.Surface & SurfaceFlags.Sky) == 0)
            {
                string sound = gun.WallSounds.Count == 1 ? gun.WallSounds[0] : gun.WallSounds[(int)(Next() % (uint)gun.WallSounds.Count)];
                Sounds.Play(new SoundEvent(sound, struck.To, Volume: WallSoundVolume, Emitter: Vitals.Emitter(shooter, SoundChannel.Impact)));
                break;
            }
        }

        for (int target = 0; target < _players.Count; target++)
        {
            HitTally hits = _tally[target];
            if (hits.Count == 0)
            {
                continue;
            }

            Vector3 way = hits.Ways.LengthSquared() > 0f ? Vector3.Normalize(hits.Ways) : forward;
            Hurt(target, new Damage(gun.Damage * hits.Count, way, gun.Push * hits.Count, DamageCause.Gun, shooter, hits.Points / hits.Count, gun.Index));
        }
    }

    /// <summary>
    /// One line from <paramref name="from"/>, walked along the map's tree: it stops at the world and
    /// its moving things, or at the nearest body other than the shooter's, which goes in the tally.
    /// A gun that passes through people tallies every body short of the wall instead. The dead are
    /// hit too, so bodies get knocked about.
    /// </summary>
    private ShotLine TraceShot(int shooter, Gun gun, Vector3 from, Vector3 line)
    {
        TraceResult wall = _shotWorld.TraceLine(from, from + (line * gun.Range), ShotSolid);
        float reach = wall.Fraction * gun.Range;
        int target = -1;
        Vector3 normal = wall.Normal;
        Vector3 struck = default;
        for (int j = 0; j < _players.Count; j++)
        {
            PlayerState other = _players[j];
            if (j == shooter || !LineBox.Meets(from, line, reach, other.Position + other.Mins, other.Position + other.Maxs, out float distance, out Vector3 face))
            {
                continue;
            }

            if (gun.PassThrough)
            {
                Tally(j, line, from + (line * distance));
                continue;
            }

            reach = distance;
            target = j;
            normal = face;
            struck = from + (line * distance);
        }

        if (target >= 0)
        {
            Tally(target, line, struck);
        }

        bool hitWall = target < 0 && wall.Hit;
        return new ShotLine(shooter, gun.Index, from, from + (line * reach), target, hitWall, normal, hitWall ? wall.Surface : default, hitWall ? wall.Model : 0);
    }

    private void Tally(int target, Vector3 line, Vector3 point)
    {
        ref HitTally hits = ref _tally[target];
        hits.Count++;
        hits.Ways += line;
        hits.Points += point;
    }

    /// <summary>A die from 0 up to 1, from the simulation's own dice.</summary>
    private float NextFraction() => (Next() >> 8) * (1f / (1 << 24));

    /// <summary>A shot winding up: whose, in which of their lives (so dying loses it), and which gun's.</summary>
    private struct WindUp(int player, int spawns, int gun, int ticksLeft)
    {
        public int Player = player;
        public int Spawns = spawns;
        public int Gun = gun;
        public int TicksLeft = ticksLeft;
    }

    /// <summary>What one shot did to one player, added up over its pellets.</summary>
    private struct HitTally
    {
        public int Count;
        public Vector3 Ways;
        public Vector3 Points;
    }
}
