using Godot;
using CaValAim.Audio;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Modes;
using CaValAim.UI;
using CaValAim.Valorant;

namespace CaValAim;

/// <summary>
/// Application root (script of Main.tscn): loads settings + the Valorant profile, applies Valorant's
/// display settings, owns the audio engine and switches between the menu and game sessions.
/// </summary>
public partial class Main : Node
{
    public static Main I { get; private set; } = null!;
    /// <summary>This copy found another CA-VAL-AIM running and is quitting (it loads nothing and saves nothing).</summary>
    bool singleInstanceExit;

    public AppSettings Settings = AppSettings.Load();
    public StatsStore Stats = StatsStore.Load();
    public List<ValorantAccount> Accounts = new();
    public ValorantProfile Valorant = new();

    Node? screen;
    internal GameSession? TrainingSession => screen as GameSession;
    /// <summary>A drill owns the screen: full frame cap. Menus stay at 60 to keep the GPU/CPU idle.</summary>
    bool inGame;

    /// <summary>Automation/dev mode (--dev): windowed 1600×900, never captures the mouse or pauses on focus loss,
    /// so test runs don't take over the desktop. Also accepts --tier N and --map key overrides (not saved).</summary>
    public bool Dev { get; private set; }
    public int? TierOverride { get; private set; }
    public string? MapOverride { get; private set; }
    /// <summary>Key of the last drill started this session (the context of a bug report), null before the first.</summary>
    public string? LastModeKey;

    /// <summary>Whether this run may write settings, stats and telemetry: always in normal play; in dev runs only with
    /// --data-dir &lt;folder&gt; --write-data (so tests can exercise saving without touching the user's real files).</summary>
    public bool SavesData => !Dev || (Paths.DataDirOverridden && CmdLine.Has("--write-data"));

    // ---- Effective settings: trainer override if set, otherwise Valorant's ----
    public float Sens => Settings.UseSensOverride ? Settings.SensOverride : Valorant.Sensitivity;
    public float SensFor(string section) => SensitivityProfiles.Resolve(Settings.CategorySensitivities, section, Settings.Dpi, Sens);

    public void SetCategorySens(string section, CategorySensitivity? profile)
    {
        if (!SensitivityProfiles.Supports(section)) return;
        Settings.CategorySensitivities ??= new();
        if (profile == null) Settings.CategorySensitivities.Remove(section);
        else Settings.CategorySensitivities[section] = profile;
        Settings.Save();
    }
    public int EnemyColorIndex => Settings.EnemyColorOverride >= 0 ? Settings.EnemyColorOverride : Valorant.EnemyHighlight;
    public Color EnemyColor
    {
        get
        {
            if (Settings.EnemyColorOverride == 4 && Color.HtmlIsValid(Settings.EnemyColorCustom))
            {
                string h = Settings.EnemyColorCustom.TrimStart('#');
                if (h.Length >= 6)
                    return new Color(Convert.ToInt32(h[..2], 16) / 255f, Convert.ToInt32(h[2..4], 16) / 255f,
                        Convert.ToInt32(h[4..6], 16) / 255f);
            }
            return UiTheme.EnemyColors[Math.Clamp(EnemyColorIndex, 0, UiTheme.EnemyColors.Length - 1)];
        }
    }
    public int WindowMode => Settings.WindowModeOverride >= 0 ? Settings.WindowModeOverride : Valorant.WindowMode;
    public bool VSync => Settings.VSyncOverride >= 0 ? Settings.VSyncOverride == 1 : Valorant.VSync;
    public int FpsCap => Settings.FpsCapOverride >= 0 ? Settings.FpsCapOverride : (int)Valorant.FrameRateLimit;
    public int Monitor => Math.Clamp(Settings.MonitorOverride >= 0 ? Settings.MonitorOverride : Valorant.MonitorIndex, 0, Math.Max(0, DisplayServer.GetScreenCount() - 1));

    public override void _Ready()
    {
        I = this;
        Boot.InstallCrashHandlers();
        // One CA-VAL-AIM at a time (dev / automated runs excepted; dev: --single-instance tests it): a second launch brings
        // this one to the front and quits.
        var startArgs = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).ToArray();
        Dev = startArgs.Contains("--dev");
        // Latch read-only before anything can save: Reimport() below persists an imported sensitivity, and a dev run with
        // --data-dir must never touch that folder unless it also asked for --write-data.
        AppSettings.ReadOnly = !SavesData;
        if ((!Dev || startArgs.Contains("--single-instance")) && !SingleInstance.Claim())
        {
            Log.Info("CA-VAL-AIM is already running: brought that window to the front; quitting this copy");
            singleInstanceExit = true;
            GetTree().Quit();
            return;
        }
        // Old builds stored Easy/Normal/Hard; map once onto the 5 rank tiers.
        if (Settings.Tier < 0 || Settings.Tier > 4) Settings.Tier = Settings.Difficulty switch { 0 => 0, 2 => 3, _ => 2 };
        Settings.TrainingGame = OnboardingCatalog.NormalizeGame(Settings.TrainingGame);
        // Scheduling headroom for the frame loop: AboveNormal keeps input/render frames from waiting behind
        // background work (indexers, browsers) without starving the MMCSS-boosted audio thread.
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal; }
        catch { /* priority is best-effort */ }
        // 1 ms timer resolution for this process: Engine.MaxFps pacing (menus at 60, imported caps in drills)
        // sleeps via the OS timer; at the default 15.6 ms granularity that pacing judders (visible tirones
        // in menus). Per-process since Windows 10 2004, so it cannot disturb other apps.
        if (OperatingSystem.IsWindows())
        {
            try { _ = timeBeginPeriod(1); } catch { /* timer resolution is best-effort */ }
        }
        Reimport();
        Sfx.Volume = Settings.Volume;
        AddChild(new Sfx { Name = "Sfx" });
        UiTheme.Init();
        Loc.SetLanguage(Settings.Language);
        if (!Dev) ApplyDisplay();
        GetTree().Root.Title = AppInfo.Name;

        var args = startArgs;
        if (Dev)
        {
            // Dev-only layout/QA overrides (never saved): --lang es, --rifle phantom, --ammo default|real|infinite.
            if (CmdLine.After("--lang") is { } devLang) Loc.SetLanguage(devLang);
            if (CmdLine.After("--rifle") is { } rifle) Settings.PrimaryRifle = rifle.Equals("phantom", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            // --dm-difficulty easy|medium|hard|nightmare, --dm-players N: the menu Deathmatch's lobby (not saved).
            if (CmdLine.After("--dm-difficulty") is { } dmd)
                Settings.DmDifficulty = dmd.ToLowerInvariant() switch { "easy" => 0, "hard" => 2, "nightmare" => 3, _ => 1 };
            if (int.TryParse(CmdLine.After("--dm-players"), out int dmp)) Settings.DmPlayers = dmp;
            if (CmdLine.After("--ammo") is { } ammo)
                Settings.AmmoMode = ammo.ToLowerInvariant() switch { "infinite" => 1, "real" => 0, _ => -1 };
        }
        if (args.Contains("--coach-analyze"))
        {
            // Dev tool: analyse saved telemetry and quit (works with --headless).
            Analysis.CoachCli.Run(args);
            GetTree().Quit();
            return;
        }
        if (Dev && CmdLine.After("--print-licenses") is { } licenses)
        {
            // Build tool (works with --headless): the open-source notices for THIRD-PARTY-NOTICES.txt.
            GetTree().Quit(AboutLicenses.WriteFile(licenses) ? 0 : 1);
            return;
        }
        if (Dev && args.Contains("--export-routines"))
        {
            // Dev tool (works with --headless): write the four Excel-friendly routine tables and quit. The same code
            // backs ROUTINES → DATA → EXPORT ALL CSV, so this checks the real export without opening a window.
            try
            {
                foreach (var file in RoutineLibrary.ExportAll()) GD.Print($"[routines] {file}");
                GetTree().Quit();
            }
            catch (Exception e)
            {
                Log.Error($"--export-routines failed: {e.Message}");
                GetTree().Quit(1);
            }
            return;
        }
        PickFirstRunQuality();
        Log.Info($"CA-VAL-AIM {AppInfo.Version}; language {Loc.Language}; {SysInfo.Summary}; quality {Settings.Quality}{(Settings.AutoQualityReason != null ? $" (auto: {Settings.AutoQualityReason})" : "")}; " +
                 $"data {Paths.DataDir}{(Paths.DataDirProblem != null ? $" [{Paths.DataDirProblem}]" : "")}; " +
                 $"VALORANT {(Valorant.Found ? "imported" : Valorant.Status.ToString())}; logs {Paths.LogDir}");
        if (Dev && args.Contains("--keybind-dump"))
        {
            // Dev tool (works with --headless): the resolved VALORANT keybinds (defaults + BackupKeybinds.json overrides).
            GD.Print($"[keybinds] {(Valorant.Found ? "imported account" : "no account: VALORANT defaults")}");
            foreach (var line in Valorant.Binds.Dump().Split('\n')) GD.Print("[keybinds] " + line);
            GetTree().Quit();
            return;
        }
        if (Dev && args.Contains("--profile-dump"))
        {
            // Dev tool (works with --headless): what the VALORANT import actually produced.
            GD.Print($"[profile] account {Valorant.AccountId ?? "-"} ({Valorant.Status}); {Valorant.Source}");
            GD.Print($"[profile] dir {Paths.ValorantConfigDir}");
            GD.Print($"[profile] sensitivity {Valorant.Sensitivity} fromFile={Valorant.SensFromFile} custom={Settings.UseSensOverride} override={Settings.SensOverride} last={Settings.ValorantSens} effective={Sens}");
            var xh = Valorant.Crosshair;
            GD.Print($"[profile] crosshair '{xh.Name}' advanced={xh.UseAdvancedOptions} note={Valorant.CrosshairNote ?? "-"}");
            GD.Print($"[profile] primary color={xh.Primary.Color.ToHtml()} outline={xh.Primary.HasOutline} dot={xh.Primary.CenterDot} " +
                     $"inner={xh.Primary.Inner.Show} outer={xh.Primary.Outer.Show}");
            GetTree().Quit();
            return;
        }
        if (Dev && CmdLine.After("--spawn-dump") is { } spawnDump)
        {
            // Dev tool (works with --headless): every map's spawn points through the game's own spawn code, for
            // tools/mapgen/audit_spawns.py (--spawn-maps a,b limits the maps).
            GetTree().Quit(Maps.SpawnAudit.Run(spawnDump, CmdLine.After("--spawn-maps")));
            return;
        }
        if (Dev && args.Contains("--culture-test"))
        {
            // Dev self-test (works with --headless): parsers and number formatting under the current culture.
            int failures = CultureCheck.Run();
            GetTree().Quit(failures == 0 ? 0 : 1);
            return;
        }
        if (Dev && args.Contains("--local-model-check"))
        {
            int failures = Analysis.LocalModelChecks.Run(line => GD.Print(line));
            GetTree().Quit(failures == 0 ? 0 : 1);
            return;
        }
        if (Dev && args.Contains("--bugreport-test"))
        {
            // Dev self-test (works with --headless): bug report redaction, JSON shape and size limits.
            int failures = BugReport.SelfTest();
            GetTree().Quit(failures == 0 ? 0 : 1);
            return;
        }
        if (Dev && args.Contains("--routine-playback-check"))
            Callable.From(() => AddChild(new RoutinePlaybackCheck())).CallDeferred();
        if (Dev && args.Contains("--preview-check"))
        {
            // Dev self-test (works with --headless --fixed-fps 60): every drill's preview demo plays and saves nothing.
            Callable.From(() => AddChild(new CaValAim.UI.PreviewCheck())).CallDeferred();
        }
        if (Dev && args.Contains("--throw-test")) throwTest = 61; // dev: prove callback/task exceptions reach the log
        WhatsNew.Prepare(Settings);  // "What's new" panel after an update (dev: --whats-new [fromVersion])
        UpdatesPrompt.Prepare(Settings); // opt-in "Check GitHub for new versions?" (dev: --updates-prompt, --updates-consent yes|no)
        // Automatic support prompts stay disabled: donations and contact open only from explicit Settings actions.
        Updater.Init();              // how this copy updates itself; finishes / gives up on an update started last run
        UpdateCheck.StartupCheck();  // only once the player opted in: at startup and every 6 h (dev: --update-test <version>, --update-source <url>)
        int ti = Array.IndexOf(args, "--tier");
        if (ti >= 0 && ti + 1 < args.Length && int.TryParse(args[ti + 1], out var tv)) TierOverride = Math.Clamp(tv, 0, 4);
        int mi = Array.IndexOf(args, "--map");
        if (mi >= 0 && mi + 1 < args.Length) MapOverride = args[mi + 1];
        if (Dev)
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            // Dev "--window WxH" (e.g. 1280x720, 1024x768, 1720x720) for layout tests at other resolutions / aspects.
            DisplayServer.WindowSetSize(DevWindowSize(CmdLine.After("--window")) ?? new Vector2I(1600, 900));
            // Dev "--render-size WxH" (e.g. 2560x1440): lay out at that size, scaled into the window (layouts bigger than the monitor).
            if (DevWindowSize(CmdLine.After("--render-size")) is { } rs)
            {
                GetTree().Root.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
                GetTree().Root.ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
                GetTree().Root.ContentScaleSize = rs;
            }
            DisplayServer.WindowSetPosition(DisplayServer.ScreenGetPosition(Monitor) + new Vector2I(60, 60));
        }
        ApplyFps();
        int i = Array.IndexOf(args, "--mode");
        var make = i >= 0 && i + 1 < args.Length ? ModeRegistry.Find(args[i + 1]) : null;
        // A downloaded update is installed now, before the menu (never mid-drill): "Updating CA-VAL-AIM…", then the
        // installer / portable swap starts the new version and this one quits.
        bool updating = make == null && Updater.ShouldApplyAtStartup();
        noTransitions = Dev && args.Contains("--no-transitions");
        if (make != null)
        {
            // Dev fixtures can share an initial random seed across simulated players.
            int? fixtureSeed = Dev && int.TryParse(CmdLine.DevAfter("--seed"), out int seed) ? seed : null;
            SetScreen(new GameSession(make) { ComparisonSeed = fixtureSeed, FreePlay = Dev && args.Contains("--freeplay") });
        } // dev "--mode": straight in, as the automated checks expect
        else if (updating) SetScreen(new UpdatingScreen());
        else if (!Settings.OnboardingCompleted && (Settings.IsNew && !Dev || Dev && args.Contains("--onboarding")))
            SetScreen(new OnboardingScreen());
        else ShowMenu();
        if (updating) return;
        // Dev-only: "--screen settings|about|stats|sensitivity|converter" opens that screen directly (MenuScreen handles "profile").
        switch (Dev ? CmdLine.After("--screen")?.ToLowerInvariant() : null)
        {
            case "settings":
                if (Dev && Enum.TryParse<SettingsScreen.Page>(CmdLine.DevAfter("--settings-page"), true, out var settingsPage)
                    && Enum.IsDefined(settingsPage))
                    SettingsScreen.StartPage = settingsPage;
                Callable.From(ShowSettings).CallDeferred();
                break;
            case "about": SettingsScreen.StartPage = SettingsScreen.Page.About; Callable.From(ShowSettings).CallDeferred(); break;
            case "stats": Callable.From(ShowStats).CallDeferred(); break;
            case "aicoach" or "ai-coach": Callable.From(ShowAiCoach).CallDeferred(); break;
            case "taskstudio" or "tasks": Callable.From(ShowTaskStudio).CallDeferred(); break;
            case "reaction" or "reactions": Callable.From(ShowReactionStats).CallDeferred(); break;
            case "senslab" or "sens-lab": Callable.From(ShowSensLab).CallDeferred(); break;
            case "skilldrills":
                var sk = CmdLine.After("--skill") ?? "flicking";
                Callable.From(() => ShowSkillDrills(Enum.TryParse<Analysis.Skill>(sk, true, out var parsed) ? parsed : Analysis.Skill.Flicking)).CallDeferred();
                break;
            case "sensitivity": Callable.From(ShowSensitivity).CallDeferred(); break;
            case "converter" or "sens-converter": Callable.From(ShowSensitivityConverter).CallDeferred(); break;
            case "preparation" or "prep": Callable.From(() => ShowPreparation(CmdLine.After("--prep") ?? "full")).CallDeferred(); break;
            case "favorites": Callable.From(() => ShowScreen(new FavoritesScreen())).CallDeferred(); break;
            case "practice": Callable.From(ShowPractice).CallDeferred(); break;
            case "warmup" or "lockin": Callable.From(ShowLockIn).CallDeferred(); break;
            case "agents": Callable.From(ShowAgents).CallDeferred(); break; // + --agent jett, --agent-go routine|<drill> (AgentsScreen)
            case "academy": Callable.From(() => ShowAcademy(CmdLine.After("--technique"))).CallDeferred(); break;
            case "mechanics": Callable.From(ShowMechanics).CallDeferred(); break;
            case "playlists": Callable.From(ShowPlaylists).CallDeferred(); break;
            case "routines" or "guide" or "glossary" or "data" or "credits":
                RoutinesScreen.DevTab = CmdLine.After("--tab") ?? CmdLine.After("--screen");
                RoutinesScreen.DevTerm = CmdLine.After("--term");
                RoutinesScreen.DevRoutine = CmdLine.After("--routine");
                Callable.From(ShowRoutines).CallDeferred();
                break;
        }
        // Dev-only: open the real matched A/B setup for screenshots; no round starts until its button is pressed.
        if (Dev && make == null && CmdLine.After("--sens-compare") is { } candidateText
            && float.TryParse(candidateText, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float candidate))
            Callable.From(() => PracticeScreen.Compare(candidate)).CallDeferred();
        // Dev-only: start a built-in community routine straight away (layout and playlist smoke tests).
        if (Dev && CmdLine.After("--play-routine") is { } routineId)
            Callable.From(() =>
            {
                if (RoutineLibrary.Find(routineId) is { } routine && routine.Play())
                    GD.Print($"[routines] playing {routine.Id}");
                else
                    GD.PrintErr($"[routines] cannot play '{routineId}'");
            }).CallDeferred();
        // Dev-only: "--lockin short|standard|training" (or the older "--warmup") starts a Lock-In; "demo", "demo-details",
        // "demo-breath" show those screens with made-up data. See WarmupRunner for --wuquick, --lockin-checkin E,C, --wuquit.
        if (Dev && make == null && (CmdLine.After("--lockin") ?? CmdLine.After("--warmup")) is { } wu) Callable.From(() => Warmup.WarmupRunner.StartDev(wu)).CallDeferred();
        // Dev-only: "--rewind-file run.vtt [--rewind-code CODE] [--rewind-at S]" opens the Rewind of a saved run.
        if (Dev && make == null && CmdLine.After("--rewind-file") is { } rf) Callable.From(() => RewindScreen.OpenDevFile(rf)).CallDeferred();
        // Dev-only: "--plays-file run.vtt [--plays-seconds]" opens its play-by-play list (screenshots of the per-play
        // review), or its second-by-second tab directly.
        if (Dev && make == null && CmdLine.After("--plays-file") is { } pf) Callable.From(() => PlaysScreen.OpenDevFile(pf, CmdLine.Has("--plays-seconds"))).CallDeferred();
        Analysis.CoachWarmUp.Start(); // JIT the coach off the main thread before the first results screen
        // Dev-only: "--screenshot <path prefix> --screenshot-at 3,5.5,9" saves the game's own frame (any screen, DPI-proof,
        // works on a locked desktop) as <prefix>_<n>.png at those seconds after start, then quits after the last one.
        // "--screenshot-jpeg" is the same capture saved as quality-72 JPEG for lightweight visual reviews.
        if (Dev && (CmdLine.After("--screenshot") ?? CmdLine.After("--screenshot-jpeg")) is { } shotPrefix)
        {
            bool jpeg = CmdLine.After("--screenshot-jpeg") != null;
            var times = (CmdLine.After("--screenshot-at") ?? "3").Split(',')
                .Select(s => float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1)
                .Where(v => v >= 0).OrderBy(v => v).ToList();
            for (int n = 0; n < times.Count; n++)
            {
                int idx = n;
                bool last = n == times.Count - 1;
                GetTree().CreateTimer(times[n]).Timeout += () =>
                {
                    var img = GetViewport().GetTexture().GetImage();
                    string path = $"{shotPrefix}_{idx}.{(jpeg ? "jpg" : "png")}";
                    if (jpeg) img.SaveJpg(path, .72f); else img.SavePng(path);
                    GD.Print($"[screenshot] t={times[idx]:0.0}s {path} ({screen?.GetType().Name})");
                    if (last) GetTree().Quit();
                };
            }
        }
    }

    static Vector2I? DevWindowSize(string? wxh)
    {
        var p = wxh?.ToLowerInvariant().Split('x');
        return p is { Length: 2 } && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h) && w >= 320 && h >= 240
            ? new Vector2I(w, h) : null;
    }

    /// <summary>First run (no settings file): Low on integrated / virtual / software GPUs and on the Compatibility
    /// renderer, else the default Medium. A quality the user saved is never touched.</summary>
    void PickFirstRunQuality()
    {
        if (!Settings.IsNew) return;
        var (q, reason) = SysInfo.AutoQuality();
        Settings.Quality = q;
        Settings.AutoQualityReason = reason;
    }

    // VALORANT rewrites its config when the game closes or applies a settings change; while CA-VAL-AIM sits in a menu,
    // pick those writes up so the sens and the crosshair the drills use are the ones the player sees in-game.
    long valorantStamp;
    double valorantPoll;

    /// <summary>Newest write time of every file <see cref="Reimport"/> reads (0 when there is none).</summary>
    long ValorantStamp()
    {
        long t = 0;
        void Add(string? f)
        {
            try { if (f != null && File.Exists(f)) t = Math.Max(t, File.GetLastWriteTimeUtc(f).Ticks); } catch { }
        }
        try
        {
            foreach (var a in Accounts)
            {
                Add(Path.Combine(a.Folder, "Windows", "RiotUserSettings.ini"));
                Add(Path.Combine(a.Folder, "WindowsClient", "GameUserSettings.ini"));
                Add(Path.Combine(a.Folder, "WindowsClient", "BackupKeybinds.json"));
            }
            if (Paths.ValorantConfigDir is { } root)
            {
                Add(Path.Combine(root, "WindowsClient", "GameUserSettings.ini"));
                Add(Path.Combine(root, "WindowsClient", "RiotLocalMachine.ini"));
            }
        }
        catch { }
        return t;
    }

    public void Reimport()
    {
        float before = Settings.ValorantSens;
        if (!Settings.UseValorantConfig)
        {
            Accounts = new();
            Valorant = new ValorantProfile { Source = "CA-VAL-AIM standard configuration" };
            valorantStamp = 0;
            if (screen is CaValAim.UI.SettingsScreen standardSettings) standardSettings.RefreshAll();
            return;
        }
        Accounts = ValorantImporter.FindAccounts();
        var acc = Accounts.FirstOrDefault(a => a.Id == Settings.AccountId) ?? Accounts.FirstOrDefault();
        Valorant = ValorantImporter.Load(acc);
        valorantStamp = ValorantStamp();
        bool dirty = false;
        // A CUSTOM sensitivity that still equals the previous import was copied from VALORANT (the source toggle and the
        // Sens Lab do that): follow the new value instead of freezing the copy at whatever the game had at that moment.
        // Only when the import actually found VALORANT: its not-found default (1.0) must never overwrite a custom sens.
        if (Valorant.Found && Settings.UseSensOverride && before > 0 && MathF.Abs(Settings.SensOverride - before) <= 0.0005f && Valorant.Sensitivity != before)
        {
            Settings.SensOverride = Valorant.Sensitivity;
            dirty = true;
        }
        if (Valorant.Found && Valorant.Sensitivity > 0 && Valorant.Sensitivity != before)
        {
            Settings.ValorantSens = Valorant.Sensitivity;
            dirty = true;
        }
        if (dirty) Settings.Save();
        if (screen is CaValAim.UI.SettingsScreen ss) ss.RefreshAll();
    }

    void SetScreen(Node n)
    {
        // Crossfade: a still of the outgoing screen lies over the new one and fades out (UI/MinimalKit.cs ScreenFade), so
        // a screen change never shows an empty or half-built frame. Not on the first screen, in headless runs, or when
        // the dev flag --no-transitions asks for instant switches (pixel-exact screenshots).
        Image? still = screen != null && IsInstanceValid(screen) && !noTransitions &&
            screen is not GameSession && n is not GameSession ? ScreenFade.Capture(GetViewport()) : null;
        if (screen is GameSession oldSession) oldSession.ParkViewmodel(); // keep the gun build for the next drill
        screen?.QueueFree();
        screen = n;
        inGame = n is GameSession; // before AddChild: the session's _Ready restarts the drill and asks for the frame rate
        AddChild(n);
        ApplyFps();
        foreach (var c in GetChildren()) if (c is ScreenFade old) old.QueueFree();
        if (still != null) AddChild(new ScreenFade(still));
    }

    bool noTransitions;

    /// <summary>Tier in effect (dev override or the saved setting).</summary>
    public int Tier => TierOverride ?? Settings.Tier;
    public string MapKey => MapOverride ?? Settings.MapKey;

    /// <summary>Rifle used by drills that accept either Vandal or Phantom (Spray Control keeps its own).</summary>
    public WeaponKind PrimaryRifle => Settings.PrimaryRifle == 1 ? WeaponKind.Phantom : WeaponKind.Vandal;

    /// <summary>Applies the explicit first-run/configuration-source choice. Standard mode substitutes the built-in
    /// profile and defaults; import mode reads VALORANT without ever modifying it.</summary>
    public void ApplyConfigurationChoice()
    {
        if (Settings.UseValorantConfig)
        {
            Settings.UseSensOverride = false;
            Settings.EnemyColorOverride = -1;
            Settings.WindowModeOverride = -1;
            Settings.MonitorOverride = -1;
            Settings.VSyncOverride = -1;
            Settings.FpsCapOverride = -1;
        }
        else
        {
            Settings.UseSensOverride = true;
            Settings.SensOverride = .4f;
            Settings.EnemyColorOverride = 0;
            Settings.WindowModeOverride = 1;
            Settings.MonitorOverride = 0;
            Settings.VSyncOverride = 0;
            Settings.FpsCapOverride = 0;
        }
        Settings.UseFinderCrosshair = false;
        Reimport();
        if (!Dev) ApplyDisplay();
        ApplyFps();
    }

    /// <summary>Finishes the first-run wizard and persists only the user's explicit choices.</summary>
    public void CompleteOnboarding()
    {
        Settings.Language = Loc.Language;
        Settings.OnboardingCompleted = true;
        ApplyConfigurationChoice();
        Settings.Save();
        ShowMenu();
    }

    /// <summary>Changes the UI language and saves it. Every screen rebuilds itself on the next frame.</summary>
    public void SetLanguage(string lang)
    {
        Loc.SetLanguage(lang);
        Settings.Language = Loc.Language;
        Settings.Save();
    }

    /// <summary>Set when a drill or warm-up is started from the Agents screen: the next <see cref="ShowMenu"/> (results →
    /// MENU, pause → Back to menu, warm-up summary) returns to the Agents screen instead of the main menu.</summary>
    public bool ReturnToAgents;

    public void ShowMenu()
    {
        PlaylistRunner.Restore();
        Warmup.WarmupRunner.Abandon(); // leaving a Lock-In mid-routine (pause → Back to menu)
        Input.MouseMode = Input.MouseModeEnum.Visible;
        if (ReturnToAgents) { ReturnToAgents = false; SetScreen(new AgentsScreen()); return; }
        SetScreen(new MenuScreen());
    }

    public void ShowAgents() => SetScreen(new AgentsScreen());
    public void ShowPlaylists() => SetScreen(new PlaylistsScreen());
    /// <summary>Voltaic/cartoon routines, cartoon's guide, the Voltaic glossary, the data table and the credits.</summary>
    public void ShowRoutines() => SetScreen(new RoutinesScreen());

    public void ShowSettings() => SetScreen(new SettingsScreen());
    /// <summary>True when the menu is in the generic aim-only mode ("other games"): no Valorant-specific
    /// content, only drills that train pure aim without player movement.</summary>
    public bool AimOnly => Settings.TrainingGame != "valorant";

    /// <summary>Only the exercises that train one coach skill (from a profile skill row click).</summary>
    public void ShowSkillDrills(Analysis.Skill skill) => SetScreen(new SkillDrillsScreen(skill));

    public void ShowStats() => SetScreen(new StatsScreen());
    /// <summary>Reaction times by category (Stats → REACTION TIMES).</summary>
    public void ShowReactionStats() => SetScreen(new ReactionStatsScreen());
    public void ShowProfile() => SetScreen(new ProfileScreen());
    public void ShowAiCoach() => SetScreen(new AiCoachScreen());
    public void ShowTaskStudio() => SetScreen(new TaskStudioScreen());
    public void ShowPractice() => SetScreen(new PracticeScreen());
    public void ShowSensLab() => SetScreen(new SensLabScreen());
    /// <summary>Focused current-sensitivity view; the complete laboratory remains <see cref="ShowSensLab"/>.</summary>
    public void ShowSensitivity() => SetScreen(new SensLabScreen { Dedicated = true });
    /// <summary>Documented hipfire and osu! physical sensitivity converter; it never writes other games' settings.</summary>
    public void ShowSensitivityConverter() => SetScreen(new SensitivityConverterScreen());
    /// <summary>Optional hands/mind guide, opened from Lock-In or the matching Academy lesson.</summary>
    public void ShowPreparation(string planId = "full", Action? back = null) => SetScreen(new PreparationScreen(planId, back));
    /// <summary>The technique library (menu ACADEMY); <paramref name="technique"/> opens that lesson.</summary>
    public void ShowAcademy() => SetScreen(new AcademyScreen());
    public void ShowAcademy(string? technique, Action? back = null) => SetScreen(new AcademyScreen(technique, back));
    /// <summary>VALORANT execution curriculum: stopping, peeking, angle clearing, firing and reaction.</summary>
    public void ShowMechanics() => SetScreen(new MechanicsScreen());
    /// <summary>The Lock-In setup screen (menu LOCK IN).</summary>
    public void ShowLockIn() => SetScreen(new Warmup.WarmupScreen());
    /// <summary>Shows any screen node (Lock-In check-in and step cards, sessions prepared with routine hooks, the hand-off).</summary>
    public void ShowScreen(Node n) => SetScreen(n);

    /// <param name="freePlay">No clock, no score, nothing saved; the drill starts over when its time is up (<see cref="GameSession.FreePlay"/>).</param>
    /// The drill is prepared on the loading screen first (its map's levels load there with a progress bar).
    public void StartMode(Func<TrainingMode> make, bool freePlay = false)
    {
        Analysis.LocalModelManager.StopDefault();
        SetScreen(new LoadingScreen(make, freePlay));
    }

    public void Quit()
    {
        Settings.Save();
        GetTree().Quit();
    }

    // ---------------- display ----------------

    /// <summary>Frame cap while the window is not focused.</summary>
    const int BackgroundFps = 12;
    bool appFocused = true;

    [System.Runtime.InteropServices.DllImport("winmm.dll")]
    static extern uint timeBeginPeriod(uint uMilliseconds);

    public void ApplyFps()
    {
        if (Dev) { Engine.MaxFps = 0; DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); return; } // benchmarkable
        int cap = FpsCap;
        bool vsync = VSync;
        // Unlimited (Valorant FrameRateLimit=0, or no override) means uncapped in both modes: with VSync off
        // the present queue stays empty, and with VSync on mailbox presenting paces itself to the refresh rate.
        // Capping Engine.MaxFps at the refresh rate alongside mailbox measured as ~1 queued frame plus severe
        // judder in Godot (mailbox needs >=2x headroom to replace the pending frame instead of waiting on it).
        int ceiling = cap > 0 ? cap : 0;
        // Only a paused drill and its results screen idle at 60: they used to keep rendering at the full in-game rate.
        // The menus are NOT capped: with no explicit cap the app runs uncapped in the foreground, exactly like a drill.
        bool idleGame = screen is GameSession { State: GameSession.St.Paused or GameSession.St.Results };
        if (idleGame) ceiling = ceiling <= 0 ? 60 : Math.Min(ceiling, 60);
        // In the background (alt-tabbed to VALORANT, minimised) nobody is looking: a few frames per second keep the
        // window alive and give the CPU and GPU back to the game.
        if (!appFocused) ceiling = ceiling <= 0 ? BackgroundFps : Math.Min(ceiling, BackgroundFps);
        Engine.MaxFps = ceiling;
        DisplayServer.WindowSetVsyncMode(vsync ? DisplayServer.VSyncMode.Mailbox : DisplayServer.VSyncMode.Disabled);
    }

    /// <summary>Mirrors Valorant's display mode, resolution and monitor (overridable in Settings).</summary>
    public void ApplyDisplay()
    {
        int mon = Monitor;
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
        DisplayServer.WindowSetCurrentScreen(mon);
        var screenPos = DisplayServer.ScreenGetPosition(mon);
        var screenSize = DisplayServer.ScreenGetSize(mon);
        switch (WindowMode)
        {
            case 0:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.ExclusiveFullscreen);
                break;
            case 1:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
                break;
            default:
                var size = new Vector2I(Math.Min(Valorant.ResX, screenSize.X - 80), Math.Min(Valorant.ResY, screenSize.Y - 100));
                DisplayServer.WindowSetSize(size);
                DisplayServer.WindowSetPosition(screenPos + (screenSize - size) / 2);
                break;
        }
    }

    double fpsLogT;

    int throwTest;

    // Dev-only "--hitches": logs every frame that took noticeably longer than the previous one, with the GC counters
    // and the current screen state, to find frame drops in real GPU runs (dev has no vsync and no fps cap).
    internal static readonly bool DevHitches = CmdLine.Has("--hitches");
    ulong hitchLastUsec;
    int hitchLastGc0, hitchLastGc1, hitchLastGc2;

    void HitchTick()
    {
        ulong now = Time.GetTicksUsec();
        if (hitchLastUsec > 0)
        {
            ulong us = now - hitchLastUsec;
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            int d0 = g0 - hitchLastGc0, d1 = g1 - hitchLastGc1, d2 = g2 - hitchLastGc2;
            if (us >= 20000 || d2 > 0)
            {
                string state = screen switch
                {
                    GameSession gs => $"{gs.Mode?.Key} state={gs.State} t={gs.Now:0.00}",
                    null => "none",
                    _ => screen.GetType().Name,
                };
                GD.Print($"[hitch] {us / 1000.0:0.0}ms gc={d0}/{d1}/{d2} total={g0}/{g1}/{g2} heap={GC.GetTotalMemory(false) / 1024}KB {state}");
            }
            hitchLastGc0 = g0; hitchLastGc1 = g1; hitchLastGc2 = g2;
        }
        hitchLastUsec = now;
    }

    public override void _Process(double delta)
    {
        if (singleInstanceExit) return;
        if (Dev && DevHitches) HitchTick();
        SingleInstance.Poll(); // a second launch asked this copy to come to the front (no-op unless this copy holds the lock)
        UpdateCheck.Poll(); // picks up the background update check's answer (cheap when idle)
        Updater.Poll();     // background update download / install (cheap when idle)
        // VALORANT's settings files are only rewritten when the game saves; check them while in a menu (never mid-drill).
        valorantPoll += delta;
        if (valorantPoll >= 2)
        {
            valorantPoll = 0;
            if (Settings.UseValorantConfig && screen is (CaValAim.UI.MenuScreen or CaValAim.UI.SettingsScreen) && ValorantStamp() != valorantStamp)
            {
                Reimport();
                Log.Info($"VALORANT settings changed on disk: re-imported (sens {Valorant.Sensitivity}, custom {Settings.UseSensOverride} {Settings.SensOverride}, crosshair '{Valorant.Crosshair.Name}')");
            }
        }
        // Dev runs log FPS so automated checks can read performance from stdout.
        if (!Dev) return;
        if (throwTest > 0)
        {
            // Frame 1: a task that faults and is never awaited; ~60 frames later collect it (fires
            // UnobservedTaskException) and throw from this callback (Godot logs it and keeps running).
            if (--throwTest == 60) System.Threading.Tasks.Task.Run(() => throw new InvalidOperationException("throw-test: exception in a background task"));
            if (throwTest == 0)
            {
                GC.Collect(); GC.WaitForPendingFinalizers();
                throw new InvalidOperationException("throw-test: exception in Main._Process");
            }
        }
        fpsLogT += delta;
        if (fpsLogT >= 2.0) { fpsLogT = 0; GD.Print($"[fps] {Engine.GetFramesPerSecond()}"); }
    }

    public override void _Input(InputEvent e)
    {
        if (singleInstanceExit) return;
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F11 })
        {
            Settings.WindowModeOverride = WindowMode == 2 ? 1 : 2;
            Settings.Save();
            ApplyDisplay();
        }
    }

    /// <summary>The log's last line on a normal exit (quit, window closed, update restart). A crash never gets here, so a
    /// bug report treats the previous session's log without it as a crash and attaches its end too.</summary>
    public override void _ExitTree()
    {
        Analysis.LocalModelManager.StopDefault();
        CaValAim.Game.Weapon.Viewmodel.ClearParked();
        MapArt.Clear();
        World.RealMap.ClearPreloaded();
        if (I == this) Log.Info(BugReport.CleanExit);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest && !singleInstanceExit) Settings.Save();
        // Focus in / out (and the window's own focus, which Windows reports separately) decide the background cap.
        if (!singleInstanceExit && (what == NotificationApplicationFocusIn || what == NotificationApplicationFocusOut
            || what == NotificationWMWindowFocusIn || what == NotificationWMWindowFocusOut))
        {
            bool focused = what == NotificationApplicationFocusIn || what == (int)NotificationWMWindowFocusIn;
            // A minimised window doesn't always raise a focus notification: ask the window server.
            if (focused && DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Minimized) focused = false;
            appFocused = focused;
            // Deferred: a running drill pauses itself on the same notification, and the cap depends on its state.
            Callable.From(ApplyFps).CallDeferred();
        }
    }
}
