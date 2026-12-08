using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SimpleFps.Core;
using SimpleFps.Core.Bake;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Pickups;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;
using SimpleFps.Game.Player;
using SimpleFps.Game.Ui;
using SimpleFps.Game.World;
using FileAccess = System.IO.File;
using SysVector3 = System.Numerics.Vector3;

namespace SimpleFps.Game;

/// <summary>
/// Entry scene: the map list, then a map with you in it. Game flags go after a bare "--":
/// --map=name (skip the list and play it)  --spawn=number  --smoke-test  --shot=file.png (save a
/// picture and quit)  --panel (open the tuning panel in that picture)  --menu (open the Esc menu in
/// that picture)  --list (open the map list even with --smoke-test or --shot)
/// --textures=original|highres (for this run only, not saved)  --pitch=degrees (start looking down,
/// or up if negative).
/// The smoke test and --shot skip the list and play ringbase, unless --map names another map. With
/// --list, --shot takes a picture of the list, and the smoke test picks the map from the list, goes
/// back to the list through the Esc menu, and picks it again before hopping.
/// </summary>
public partial class Main : Node
{
    private const string DefaultMap = "ringbase";
    private const string TuningFile = "user://tuning.json";
    private const string GunsFile = "user://guns.json";
    private const string OptionsFile = "user://options.json";
    private const string PickupsFile = "user://pickups.json";
    private const int FramesBeforeShot = 150;
    private const int SmokeTestTicks = 240;

    /// <summary>The longest quitting waits for the audio thread to let go of the sounds.</summary>
    private const ulong QuitBackstopMs = 3000;

    private const string Controls =
        "WASD move, Space jump (hold to hop), Ctrl crouch, left mouse fire, 1-0 or the wheel change gun\n" +
        "Tab tuning panel, R back to the start, V fly (Q/E down/up, Shift fast), Esc menu (Resume, Map list, Quit)\n" +
        "T flips between high-res and original textures";

    private static readonly Color SkyColour = new(0.33f, 0.42f, 0.55f);

    private readonly TuningPanel _panel = new();
    private readonly MapMenu _menu = new();
    private readonly PauseMenu _pause = new();
    private readonly MapMessage _message = new();
    private readonly Hud _hud = new();
    private readonly MoveSettings _settings = LoadSettings();
    private readonly Arsenal _arsenal = LoadArsenal();
    private readonly PlayerOptions _options = LoadOptions();
    private readonly PickupRules _pickups = PickupRules.Load();
    private Label _status = null!;
    private MapCache _cache = null!;
    private string _content = "";
    private string _cacheFolder = "";
    private TextureSet _textureSet;

    private MapView? _view;
    private WorldTextures? _textures;
    private WorldSounds? _sounds;
    private bool _quitting;
    private LocalPlayer? _player;
    private Simulation? _sim;
    private int _standInsAsked;
    private BakedMap? _map;
    private SysVector3 _spawn;
    private string _mapTitle = "";
    private string? _lastMap;
    private Task<bool> _loading = Task.FromResult(false);

    public override void _Ready()
    {
        string[] args = OS.GetCmdlineUserArgs();
        string engine = Engine.GetVersionInfo()["string"].AsString();
        GD.Print($"{GameInfo.Title}: Godot {engine}, {GameInfo.TickRate} ticks a second");

        Engine.PhysicsTicksPerSecond = GameInfo.TickRate;
        GetTree().AutoAcceptQuit = false;
        RenderingServer.SetDefaultClearColor(SkyColour);

        _status = new Label { Position = new Vector2(16, 12) };
        var overlay = new CanvasLayer();
        overlay.AddChild(_status);
        AddChild(overlay);

        string root = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), ".."));
        _content = FindContent(root);
        _cacheFolder = Path.Combine(root, "cache");
        _cache = new MapCache(Path.Combine(_content, "maps"), Path.Combine(_cacheFolder, "maps"));
        _textureSet = Flag(args, "--textures=") switch
        {
            "original" => TextureSet.Original,
            "highres" => TextureSet.HighRes,
            _ => _options.HighResTextures ? TextureSet.HighRes : TextureSet.Original,
        };

        LoadPickupTuning();
        _panel.Build(_settings, _arsenal, _options, _pickups);
        AddChild(_panel);

        _menu.Build();
        _menu.MapChosen += name =>
        {
            if (_loading.IsCompleted)
            {
                _loading = PlayFromList(name);
            }
        };
        AddChild(_menu);

        _pause.Build();
        _pause.ResumeChosen += Resume;
        _pause.MapListChosen += BackToList;
        _pause.QuitChosen += () => QuitGame();
        AddChild(_pause);

        _message.Build();
        AddChild(_message);

        _hud.Build();
        AddChild(_hud);

        string? mapFlag = Flag(args, "--map=");
        string? shot = Flag(args, "--shot=");
        bool smokeTest = args.Contains("--smoke-test");

        if (args.Contains("--list") || (mapFlag is null && shot is null && !smokeTest))
        {
            OpenMapList();
            if (smokeTest)
            {
                RunListSmokeTest(mapFlag ?? DefaultMap);
            }
            else if (shot is not null)
            {
                SaveShot(shot);
            }

            return;
        }

        string? error = ShowMap(mapFlag ?? DefaultMap, Flag(args, "--spawn="));

        if (smokeTest)
        {
            if (error is null)
            {
                // Both ways, so the second flip times the set that's already loaded.
                FlipTextures(save: false);
                FlipTextures(save: false);
            }

            GD.Print(error is null && RunSmokeTest() && CheckGuns() && CheckSounds() ? "smoke test ok" : "smoke test failed");
            QuitGame(error is null ? 0 : 1);
            return;
        }

        if (shot is not null)
        {
            _status.Text = error ?? "";
            if (args.Contains("--panel"))
            {
                _panel.Toggle();
            }

            if (args.Contains("--menu") && error is null)
            {
                OpenPauseMenu();
            }

            SaveShot(shot);
            return;
        }

        if (error is null)
        {
            // Grabbed from the start, so looking around works without a click first.
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
        else
        {
            OpenMapList(error);
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest)
        {
            QuitGame();
        }
    }

    public override void _Input(InputEvent @event)
    {
        // With no map, the map list handles its own keys.
        if (@event is not InputEventKey { Pressed: true, Echo: false } key || _player is null)
        {
            return;
        }

        // Picked up here, before the controls see them, because a focused slider would otherwise swallow Tab.
        switch (key.PhysicalKeycode)
        {
            case Key.Tab when !_pause.IsOpen:
            case Key.Escape when _panel.IsOpen:
                ToggleTuning();
                break;

            case Key.Escape when _pause.IsOpen:
                Resume();
                break;

            case Key.Escape:
                OpenPauseMenu();
                break;

            case Key.T when !_pause.IsOpen:
                FlipTextures(save: true);
                break;

            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (_mapTitle.Length > 0)
        {
            string textures = _textureSet == TextureSet.HighRes ? "high-res" : "original";
            _status.Text = $"{_mapTitle}, {Engine.GetFramesPerSecond()} fps, {textures} textures\n{_player?.Status}\n{Controls}";
        }

        // The panel's slider takes effect at once.
        int standIns = (int)_settings.StandIns;
        if (_sim is not null && standIns != _standInsAsked)
        {
            _standInsAsked = standIns;
            _sim.SetStandIns(standIns);
            GD.Print($"stand-ins: {_sim.StandInCount} of {standIns} asked for");
        }
    }

    /// <summary>
    /// Quits, stopping the map's sounds first and waiting until the audio thread has let go of
    /// them. Godot keeps a stopped sound in the audio server's list until the audio thread next
    /// mixes (every 93 ms headless), and any still in that list at exit are reported as leaked:
    /// a WAV stream and its playback for each sound playing. So this waits for two mixes to start
    /// after the stop, which means one whole mix has run since, then one more frame for the main
    /// thread to free what the mix let go. A sound let go but not yet freed is freed with the audio
    /// server at exit. The timer is only a backstop, for a machine with no audio running at all.
    /// </summary>
    private async void QuitGame(int exitCode = 0)
    {
        if (_quitting)
        {
            return;
        }

        _quitting = true;
        if (_sounds is not null)
        {
            List<ulong> held = _sounds.StopForQuit();
            _sounds.QueueFree();
            _sounds = null;

            ulong started = Time.GetTicksMsec();
            int frames = 0, mixes = 0;
            double sinceMix = AudioServer.GetTimeSinceLastMix();
            while (mixes < 2 && held.Any(GodotObject.IsInstanceIdValid) && Time.GetTicksMsec() - started < QuitBackstopMs)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                frames++;

                // The time since the last mix only ever goes down when a new mix starts.
                double now = AudioServer.GetTimeSinceLastMix();
                mixes += now < sinceMix ? 1 : 0;
                sinceMix = now;
            }

            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            int left = held.Count(GodotObject.IsInstanceIdValid);
            string how = mixes >= 2 || left == 0 ? "let go" : "NOT let go, gave up";
            GD.Print($"quit: {held.Count} sound objects {how} after {mixes} mixes, {frames + 1} frames, {Time.GetTicksMsec() - started} ms; {held.Count - left} freed, {left} to be freed at exit");
        }

        GetTree().Quit(exitCode);
    }

    private static string? Flag(string[] args, string prefix) =>
        args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];

    private static MoveSettings LoadSettings()
    {
        string path = ProjectSettings.GlobalizePath(TuningFile);
        return FileAccess.Exists(path) ? MoveSettings.FromJson(FileAccess.ReadAllText(path)) : new MoveSettings();
    }

    /// <summary>The built-in guns, with the tuning panel's numbers from last time on top.</summary>
    private static Arsenal LoadArsenal()
    {
        Arsenal arsenal = Arsenal.Load();
        string path = ProjectSettings.GlobalizePath(GunsFile);
        if (FileAccess.Exists(path))
        {
            arsenal.ApplyTuning(FileAccess.ReadAllText(path));
        }

        return arsenal;
    }

    /// <summary>The panel's pickup numbers from last time, on top of the built-in ones, with the arsenal's ammo amounts.</summary>
    private void LoadPickupTuning()
    {
        string path = ProjectSettings.GlobalizePath(PickupsFile);
        if (FileAccess.Exists(path))
        {
            _pickups.ApplyTuning(FileAccess.ReadAllText(path), _arsenal);
        }
    }

    private static PlayerOptions LoadOptions()
    {
        string path = ProjectSettings.GlobalizePath(OptionsFile);
        return FileAccess.Exists(path) ? PlayerOptions.FromJson(FileAccess.ReadAllText(path)) : new PlayerOptions();
    }

    /// <summary>
    /// Swaps every surface between the high-res and original textures. The other set loads the
    /// first time it's shown. Saving keeps the choice for the next run.
    /// </summary>
    private void FlipTextures(bool save)
    {
        if (_textures is null || _view is null)
        {
            return;
        }

        ulong started = Time.GetTicksMsec();
        int bakedBefore = _textures.BakedCount;
        _textureSet = _textureSet == TextureSet.HighRes ? TextureSet.Original : TextureSet.HighRes;
        _textures.Set = _textureSet;
        _view.Retexture(_textures);
        bool highRes = _textureSet == TextureSet.HighRes;
        GD.Print($"textures: {(highRes ? "high-res" : "original")} in {Time.GetTicksMsec() - started} ms, {_textures.BakedCount - bakedBefore} baked, sky {_view.SkySource ?? "missing"}");

        if (save)
        {
            _options.HighResTextures = highRes;
            FileAccess.WriteAllText(ProjectSettings.GlobalizePath(OptionsFile), _options.ToJson());
        }
    }

    private void ToggleTuning()
    {
        _panel.Toggle();
        if (_player is not null)
        {
            _player.Paused = _panel.IsOpen;
        }

        Input.MouseMode = _panel.IsOpen ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
        if (!_panel.IsOpen)
        {
            FileAccess.WriteAllText(ProjectSettings.GlobalizePath(TuningFile), _settings.ToJson());
            FileAccess.WriteAllText(ProjectSettings.GlobalizePath(GunsFile), _arsenal.TuningToJson());
            FileAccess.WriteAllText(ProjectSettings.GlobalizePath(OptionsFile), _options.ToJson());
            FileAccess.WriteAllText(ProjectSettings.GlobalizePath(PickupsFile), _pickups.TuningToJson(_arsenal));
        }
    }

    /// <summary>
    /// Reads every map's title afresh, so maps dropped in since are listed, and shows the list with
    /// the last map played highlighted.
    /// </summary>
    private void OpenMapList(string? message = null)
    {
        IReadOnlyList<MapListEntry> shown = [];
        try
        {
            ulong started = Time.GetTicksMsec();
            MapList list = MapList.Read(_cache);
            shown = list.Shown;
            GD.Print($"map list: {list.All.Count} maps read in {Time.GetTicksMsec() - started} ms, {shown.Count} shown");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PrintErr($"Couldn't read the maps: {e.Message}");
            message ??= $"Couldn't read the maps folder: {e.Message}";
        }

        Input.MouseMode = Input.MouseModeEnum.Visible;
        _menu.SetMaps(shown);
        _menu.Open(_lastMap, message);
    }

    private async Task<bool> PlayFromList(string name)
    {
        _menu.ShowMessage($"Loading {name}...");

        // Two frames, so the message is on screen before loading holds everything up.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (ShowMap(name, null) is { } error)
        {
            _menu.ShowMessage(error.Replace('\n', ' '));
            return false;
        }

        _menu.Close();
        Input.MouseMode = Input.MouseModeEnum.Captured;
        return true;
    }

    private void OpenPauseMenu()
    {
        _player!.Paused = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _pause.Open(_mapTitle);
    }

    private void Resume()
    {
        _pause.Close();
        if (_player is not null)
        {
            _player.Paused = false;
        }

        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    private void BackToList()
    {
        _pause.Close();
        UnloadMap();
        OpenMapList();
    }

    /// <summary>The tick in your ears when your shot hurts someone (a placeholder from the sound folder).</summary>
    private const string HitSound = "weapons/tink1.wav";

    private const float HitSoundVolume = 0.8f;

    /// <summary>Your shot hurt someone else: a tick only you hear, once a shot however many it hit, unless it's switched off.</summary>
    private void TickOnHit(GameEvent e, WorldSounds sounds)
    {
        if (e.Kind == GameEventKind.Hurt && e.Cause is DamageCause.Gun or DamageCause.Blast or DamageCause.Flash && e.Other == LocalPlayer.PlayerIndex && e.Player != LocalPlayer.PlayerIndex && _options.HitSound)
        {
            sounds.PlayHere(HitSound, HitSoundVolume);
        }
    }

    /// <summary>You picked something up: its line and a flash in its colour on the HUD.</summary>
    private void ShowPickup(MapEvent e, PickupView pickups)
    {
        if (e.Kind == MapEventKind.PickedUp && e.Player == LocalPlayer.PlayerIndex && e.Text is { } text)
        {
            GD.Print($"picked up: {text}");
            _hud.ShowPickup(text, pickups.ColourOf(e.Entity) ?? Colors.White);
        }
    }

    /// <summary>Loads a map and puts you in it. Returns null, or what went wrong.</summary>
    private string? ShowMap(string name, string? spawnFlag)
    {
        try
        {
            ulong started = Time.GetTicksMsec();
            (BakedMap map, bool baked) = _cache.Load(name);
            ulong mapTaken = Time.GetTicksMsec() - started;

            ulong texturesStarted = Time.GetTicksMsec();
            var textures = new WorldTextures(_content, _cacheFolder, _textureSet);
            _view = MapView.Build(map, textures);
            ulong texturesTaken = Time.GetTicksMsec() - texturesStarted;
            AddChild(_view);
            _textures = textures;

            var world = new BspCollision(map.Collision);
            MapObjects objects = MapObjects.Spawn(map, world);
            var sim = new Simulation(world, _settings, objects, _arsenal, _pickups) { SpawnSpots = SpawnSpot.Read(map.Entities) };
            SpawnSpot start = FindSpawn(sim.SpawnSpots, spawnFlag);
            _player = new LocalPlayer();
            AddChild(_player);
            TeleporterPads pads = TeleporterPads.Build(objects);
            _view.AddChild(pads);
            MoverView movers = MoverView.Build(_view, objects);
            _view.AddChild(movers);
            _player.MapEventHappened += pads.Handle;
            _player.MapEventHappened += _message.Handle;
            PickupView pickups = PickupView.Build(objects, _arsenal, _pickups);
            _view.AddChild(pickups);
            _player.MapEventHappened += e => ShowPickup(e, pickups);
            float pitch = float.TryParse(Flag(OS.GetCmdlineUserArgs(), "--pitch="), NumberStyles.Float, CultureInfo.InvariantCulture, out float wanted) ? wanted : 0f;
            _player.Begin(sim, start, pitch);
            _standInsAsked = (int)_settings.StandIns;
            sim.SetStandIns(_standInsAsked);
            StandInView standIns = StandInView.Build(sim, LocalPlayer.PlayerIndex);
            _view.AddChild(standIns);
            _player.Ticked += standIns.Ticked;
            _player.GameEventHappened += standIns.Handle;
            DamageNumbers numbers = DamageNumbers.Build(LocalPlayer.PlayerIndex, () => _options.DamageNumbers);
            _view.AddChild(numbers);
            _player.GameEventHappened += numbers.Handle;
            ShotEffects shots = ShotEffects.Build(sim);
            _view.AddChild(shots);
            _player.Ticked += shots.Ticked;
            RoundEffects rounds = RoundEffects.Build(sim);
            _view.AddChild(rounds);
            _player.Ticked += rounds.Ticked;
            _player.GameEventHappened += _hud.Handle;
            LocalPlayer player = _player;
            _hud.Follow(() => player.Current, _arsenal, _settings);
            _sim = sim;
            _sounds = WorldSounds.Build(_content, _cacheFolder, map, sim.Sounds, objects.SoundFiles.Concat(Vitals.SoundFiles).Concat(_arsenal.SoundFiles).Concat(_pickups.SoundFiles).Append(HitSound), objects.Links, i => i < sim.Players.Count ? sim.Players[i].Position : null);
            AddChild(_sounds);
            WorldSounds sounds = _sounds;
            _player.GameEventHappened += e => TickOnHit(e, sounds);

            _map = map;
            _spawn = start.Origin;
            _lastMap = name;
            _mapTitle = map.Info.Title is { } title ? $"{name}: {title}" : name;

            ulong taken = Time.GetTicksMsec() - started;
            string from = baked ? "baked" : "loaded from cache";
            string set = _textureSet == TextureSet.HighRes ? $"high-res ({textures.HighResCount} from the pack)" : "original";
            GD.Print($"map {name}: {from} in {mapTaken} ms, {_view.SurfaceCount} surfaces, {textures.LoadedCount} textures {set}, {textures.Missing.Count} missing, {textures.BakedCount} baked, textures and meshes {texturesTaken} ms (bakes {textures.CacheTime.TotalMilliseconds:F0}, to Godot {textures.UploadTime.TotalMilliseconds:F0}), {taken} ms in all");
            GD.Print($"  sky {_view.Sky.Name}: {_view.SkySource ?? "pictures missing, flat colour"}{(_view.Sky.Spins ? $", spinning {_view.Sky.DegreesPerSecond} degrees a second" : "")}");
            GD.Print($"  {objects.Summary()}; {pads.WaysIn} teleporter pads and {pads.WaysOut} exits drawn, {movers.Count} brush objects placed, {objects.All.OfType<AreaPortal>().Count()} area portals");
            GD.Print($"  {sim.SpawnSpots.Count} spawn spots, {sim.StandInCount} of {_standInsAsked} stand-ins placed");
            GD.Print($"  pickups: {pickups.Count} drawn, {objects.Pickups.Count(p => p.State == PickupState.Present)} out at the start ({string.Join(", ", objects.Pickups.Where(p => p.Handled).GroupBy(p => p.Item!.Value.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key.ToString().ToLowerInvariant()} {g.Count()}"))}), {objects.Pickups.Count(p => !p.Handled)} not built; spawning with {string.Join(", ", sim.SpawnGuns.Select(g => g.Name))}{(_pickups.SpawnWithEveryGun ? " (every gun is on)" : "")}");
            foreach (string problem in objects.Problems)
            {
                GD.Print($"  map object problem: {problem}");
            }

            foreach (string missing in textures.Missing)
            {
                GD.Print($"  missing texture: {missing}");
            }

            foreach (string problem in textures.Problems.Concat(textures.OddShapes).Concat(textures.UnlikeSkies))
            {
                GD.Print($"  {problem}");
            }

            GD.Print($"  sounds: {objects.Speakers.Count} speakers, {sim.Sounds.Loops.Count(l => l.On)} of {sim.Sounds.Loops.Count} loops on, {_sounds.AskedCount} sounds, {_sounds.BakedCount} baked, {_sounds.Refused.Count} refused, {_sounds.LoadTime.TotalMilliseconds:F0} ms");
            foreach (string problem in _sounds.Refused.Concat(_sounds.Problems))
            {
                GD.Print($"  sound refused: {problem}");
            }

            return null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            UnloadMap();
            GD.PrintErr($"Couldn't load {name}: {e.Message}");
            return $"Couldn't load {name}:\n{e.Message}";
        }
    }

    private void UnloadMap()
    {
        _view?.QueueFree();
        _player?.QueueFree();
        _sounds?.QueueFree();
        _sounds = null;
        _view = null;
        _textures = null;
        _player = null;
        _sim = null;
        _hud.Follow(null);
        _map = null;
        _mapTitle = "";
        _status.Text = "";
        _message.Clear();
    }

    /// <summary>
    /// The content folder beside the project, or the nearest one further up. A git worktree in
    /// <c>.claude/worktrees</c> has none of its own, because content isn't in git, so it uses the
    /// main folder's. Bakes still go in the worktree's own <c>cache/</c>.
    /// </summary>
    private static string FindContent(string root)
    {
        for (DirectoryInfo? dir = new(root); dir is not null; dir = dir.Parent)
        {
            string content = Path.Combine(dir.FullName, "content");
            if (Directory.Exists(Path.Combine(content, "maps")))
            {
                return content;
            }
        }

        return Path.Combine(root, "content");
    }

    /// <summary>The spawn spot <paramref name="spawnFlag"/> names by number, or the first. With none, the map's origin.</summary>
    private static SpawnSpot FindSpawn(IReadOnlyList<SpawnSpot> spots, string? spawnFlag)
    {
        if (spots.Count == 0)
        {
            return new SpawnSpot(SysVector3.Zero, 0f);
        }

        int index = int.TryParse(spawnFlag, NumberStyles.Integer, CultureInfo.InvariantCulture, out int wanted)
            ? Math.Clamp(wanted, 0, spots.Count - 1)
            : 0;
        return spots[index];
    }

    /// <summary>
    /// Proves input, simulation and map are joined up, with no window needed. Hops in a simulation
    /// of its own, built from the loaded map just as the player's was, so frames that pass while the
    /// map list is in use don't move the start.
    /// </summary>
    private bool RunSmokeTest()
    {
        var world = new BspCollision(_map!.Collision);
        MapObjects objects = MapObjects.Spawn(_map, world);
        var sim = new Simulation(world, _settings, objects, _arsenal, _pickups);
        sim.AddPlayer(_spawn);
        var picked = new List<string>();
        for (int i = 0; i < SmokeTestTicks; i++)
        {
            sim.Tick([new MoveCommand(i * 0.5f, 0, 1, 0, Jump: true)]);
            picked.AddRange(objects.Events.Where(e => e.Kind == MapEventKind.PickedUp).Select(e => e.Text ?? ""));
        }

        PlayerState s = sim.Players[0];
        GD.Print($"after {SmokeTestTicks} ticks of hopping: speed {s.FlatSpeed:F0}, at {s.Position}");

        // Pickups don't move anyone, so the hop ends where it did before 5c, whatever it picks up on the way.
        GD.Print($"pickups: {objects.Pickups.Count(p => p.State != PickupState.Hidden)} of {objects.Pickups.Count} out; the hop picked up {(picked.Count > 0 ? string.Join(", ", picked) : "nothing")}");
        return s.FlatSpeed > 1f;
    }

    /// <summary>
    /// Fires each built gun once from the spawn, level, the way the spawn faces, each in a
    /// simulation of its own, so the hop above is untouched. Every pellet should end at the map's
    /// walls, and each shot is drawn once, so the effects run without a window.
    /// </summary>
    private bool CheckGuns()
    {
        bool fired = true;
        foreach (Gun gun in _arsenal.Guns.Where(g => g.Ready))
        {
            var world = new BspCollision(_map!.Collision);
            var sim = new Simulation(world, _settings, MapObjects.Spawn(_map, world), _arsenal, _pickups) { SpawnSpots = SpawnSpot.Read(_map.Entities) };
            SpawnSpot start = sim.SpawnSpots.Count > 0 ? sim.SpawnSpots[0] : new SpawnSpot(_spawn, 0f);
            sim.AddPlayer(start.Origin, start.Yaw);
            sim.Give(0, gun);
            for (int i = 0; i <= Simulation.RaiseTicks; i++)
            {
                sim.Tick([new MoveCommand(start.Yaw, 0, 0, 0, Pick: i == 0 ? gun.Slot : 0)]);
            }

            ulong started = Time.GetTicksUsec();
            sim.Tick([new MoveCommand(start.Yaw, 0, 0, 0, Attack: true)]);
            ulong taken = Time.GetTicksUsec() - started;
            ShotEffects effects = ShotEffects.Build(sim);
            AddChild(effects);
            effects.Ticked();
            effects._Process(0.05);
            int marks = effects.MarkCount;
            effects.QueueFree();
            PlayerState s = sim.Players[0];
            string held = s.Gun >= 0 ? sim.Arsenal.Guns[s.Gun].Name : "no gun";
            if (gun.Flies)
            {
                fired &= s.Gun == gun.Index && CheckRound(sim, gun, held, taken);
                continue;
            }

            int walls = sim.Shots.Count(l => l.HitWall);
            int sounds = sim.Sounds.Waiting;
            GD.Print($"guns: {held} fired {sim.Shots.Count} lines, {walls} ended at a wall, longest {sim.Shots.Select(l => SysVector3.Distance(l.From, l.To)).DefaultIfEmpty(0).Max():F0} units, tick took {taken / 1000.0:F2} ms, {marks} marks drawn, {sounds} sounds");
            fired &= sim.Shots.Count > 0 && s.Gun == gun.Index;
        }

        return fired;
    }

    /// <summary>
    /// Flies the round just fired until it stops, drawing each tick, so a flying gun's round, light
    /// and blast run without a window. A bolt, rocket or the big blast's ball should stop at the
    /// map's walls, as every pellet does, and a grenade go off wherever its fuse runs out. A gun that
    /// winds up is waited for first.
    /// </summary>
    private bool CheckRound(Simulation sim, Gun gun, string held, ulong firstTick)
    {
        RoundEffects effects = RoundEffects.Build(sim);
        AddChild(effects);
        int ticks = 1;
        int drawn = 0;
        effects.Ticked();
        drawn = Math.Max(drawn, effects.FlyingCount);
        int sounds = sim.Sounds.Waiting;
        sim.Sounds.TakeWaiting(new List<SoundEvent>());
        int windUp = 0;
        while ((sim.Rounds.Count > 0 || sim.WindUpTicksLeft(0) > 0) && ticks < Simulation.RoundLifeTicks * 2)
        {
            if (sim.WindUpTicksLeft(0) > 0)
            {
                windUp++;
            }

            sim.Tick([new MoveCommand(sim.Players[0].Yaw, 0, 0, 0)]);
            ticks++;
            effects.Ticked();
            effects._Process(0.05);
            drawn = Math.Max(drawn, effects.FlyingCount);
            sounds += sim.Sounds.Waiting;
            sim.Sounds.TakeWaiting(new List<SoundEvent>());
        }

        Impact? stop = sim.Impacts.Count > 0 ? sim.Impacts[0] : null;
        int blasts = effects.BlastCount;
        int sparks = effects.SparkCount;
        int scorches = effects.ScorchCount;
        int tendrils = effects.TendrilCount;
        effects.QueueFree();
        string where = stop is { } i ? $"stopped at {(i.HitWall ? "a wall" : i.Target >= 0 ? "a body" : "nothing")} {SysVector3.Distance(i.Point, sim.Players[0].Position):F0} units away" : "never stopped";
        string wound = windUp > 0 ? $"wound up {windUp} ticks, then " : "";
        GD.Print($"guns: {held} {wound}fired a round that flew {ticks - windUp} ticks and {where}, first tick took {firstTick / 1000.0:F2} ms, {drawn} drawn, {blasts} blasts, {sparks} sparks, {scorches} scorches and {tendrils} tendrils drawn, {sounds} sounds");
        return stop is { } s && (s.HitWall || gun.Falls) && (gun.Blasts ? blasts == 1 : sparks == 1);
    }

    /// <summary>Listens from the spawn, and plays one sound through the simulation's events, which needs no window or speakers.</summary>
    private bool CheckSounds()
    {
        (bool ok, string report) = _sounds!.Check(_spawn + (SysVector3.UnitZ * (PlayerHull.SpawnLift + PlayerHull.StandingEye)));
        GD.Print(report);
        return ok;
    }

    /// <summary>The smoke test the long way round: pick from the list, Esc menu, Map list, pick again.</summary>
    private async void RunListSmokeTest(string name)
    {
        bool ok = await PickFromList(name) && RunSmokeTest();
        if (ok)
        {
            OpenPauseMenu();
            BackToList();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ok = _menu.IsOpen && _player is null && await PickFromList(name) && RunSmokeTest();
        }

        GD.Print(ok ? "smoke test ok" : "smoke test failed");
        QuitGame(ok ? 0 : 1);
    }

    private async Task<bool> PickFromList(string name)
    {
        _menu.Search(name, select: name);
        GD.Print($"map list: searched for {name}, highlighted {_menu.Selected ?? "nothing"}");
        if (_menu.Selected != name)
        {
            return false;
        }

        _menu.ChooseSelected();
        return await _loading;
    }

    private async void SaveShot(string path)
    {
        for (int i = 0; i < FramesBeforeShot; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"saved {path} at {Engine.GetFramesPerSecond()} fps");
        QuitGame();
    }
}
