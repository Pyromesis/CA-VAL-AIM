using Godot;
using CaValAim.Analysis;
using CaValAim.Audio;
using CaValAim.Core;
using CaValAim.Game.Bots;
using CaValAim.Game.Fx;
using CaValAim.Game.Replay;
using CaValAim.Game.Weapon;
using CaValAim.Modes;
using CaValAim.UI;
using CaValAim.Valorant;
using CaValAim.World;

namespace CaValAim.Game;

/// <summary>
/// One play session: builds the environment, camera, weapon and HUD; runs the countdown → running →
/// results state machine; applies Valorant mouse math, movement, weapon and the mode's logic.
/// </summary>
public partial class GameSession : Node3D, IGame
{
    public enum St { Countdown, Running, Paused, Results }

    readonly Func<TrainingMode> factory;
    public TrainingMode Mode { get; private set; } = null!;
    public St State { get; private set; }
    St resumeTo;

    // IGame
    public PlayerView View { get; } = new();
    public Mover Mover { get; private set; } = new();
    public PlayerState Player { get; } = new();
    public int Tier => Math.Clamp(playedTier ?? TierOverride ?? (Mode as TrainingMode)?.PreferredTier ?? Main.I.Tier, 0, 4);
    /// <summary>The tier this run started at: changing it in the pause menu only applies to the next run, and the results
    /// screen keeps reporting the tier that was actually played.</summary>
    int? playedTier;
    public Color Enemy => Main.I.EnemyColor;
    public Random Rng { get; private set; } = new();
    public int? ComparisonSeed { get; init; }
    public bool? SessionRecoil { get; init; }
    public bool GuidedPractice { get; init; }
    public SensitivityTrial? SensComparisonTrial { get; init; }
    public bool WarmupSession { get; init; }
    public bool CoachSuspended { get; private set; }
    public bool CanToggleWarmup => !Demo && !WarmupSession && !GuidedPractice && OnFinished == null
        && SensComparisonTrial == null && Mode.Key is not ("sensfinder" or "xhairfinder");
    public int TrainingPoints => feedbackCounter?.Score ?? 0;
    public int CurrentSensitivityPoints => feedbackCounter?.PointsAt(CurrentSens) ?? 0;
    TrainingFeedbackCounter? feedbackCounter;
    public float Now { get; private set; }
    public Node3D World { get; private set; } = null!;
    public IReadOnlyList<Box> Solid => solid;
    public int GeometryVersion { get; private set; }
    public WeaponDef? Weapon => weaponDef;
    public BlindOverlay Blind { get; private set; } = null!;

    List<Box> solid = new();
    /// <summary>Lotus' stone door (null on every other map): its collision boxes live at the end of <see cref="solid"/>.</summary>
    RevolvingDoor? door;
    int doorStart = -1;
    bool doorWasTurning;
    int navDoorStep;
    float doorNoise;
    bool nearDoor;
    bool useWasHeld;
    /// <summary>Dev-only <c>--doorlog</c>: prints the door angle and the player's feet while testing the door.</summary>
    static readonly bool DevDoorLog = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).Contains("--doorlog");
    float devDoorT;
    /// <summary>Dev-only <c>--ropelog</c>: prints the player's feet and rope state while testing the ascender.</summary>
    static readonly bool DevRopeLog = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).Contains("--ropelog");
    float devRopeT;
    /// <summary>Prompt for a world interaction (the stone door's button) shown when the mode has no prompt of its own.</summary>
    public string? WorldPrompt { get; private set; }
    readonly List<Box> doorBoxes = new();
    WeaponDef? weaponDef;
    readonly Dictionary<WeaponKind, (int Ammo, int Reserve)> slotAmmo = new();
    public WeaponController? Gun { get; private set; }
    Viewmodel? viewmodel;
    Camera3D cam = null!;
    Node3D envRoot = null!;
    // The built environment (range/map visuals + collision) is static during a run, so a Restart with the same map,
    // tier extras and quality keeps it instead of rebuilding the whole scene. Rebuilding also made the next rendered
    // frame upload every mesh/material again (~20 ms hitch, visible in free play's straight-in loop).
    string? envMapKey;
    int envQuality = -1;
    List<Box>? envExtras;
    List<Box>? envSolid;
    public float Countdown { get; private set; }
    float feetY; // player body feet height; jumping / falling state lives in Mover (MovementBody.cs)
    bool firePressedEdge, fireHeld, fireTap, adsHeld, wasReloading;
    public RunRecord? Record { get; private set; }
    /// <summary>Aim-coach review of the run that just finished (results screen).</summary>
    public RunReview? Review { get; private set; }
    public int AiRevision { get; private set; }
    /// <summary>Everything recorded during the current run (frames, shots, events).</summary>
    public RunTelemetry Telemetry { get; private set; } = new();
    float frameDx, frameDy;
    int lastStopCount;
    // Anti-Mirroring: previous focused target, to derive its lateral and angular velocity between frames.
    bool hasFocusPrev;
    int lastFocusId;
    float lastFocusT, lastFocusYaw;
    Vector3 lastFocusPos;
    static readonly string? TelemetryOut = ArgAfter("--telemetry-out");

    static string? ArgAfter(string flag)
    {
        var a = CmdLine.All; // cached once at startup: this is also read every frame in dev runs (--duration)
        int i = Array.IndexOf(a, flag);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
    public int PrevBest { get; private set; }
    /// <summary>Progressive difficulty: the tier this run was played at and the tier the next run will use (null = no
    /// change; the results screen shows them as a note).</summary>
    public int? ProgressiveFrom { get; private set; }
    public int? ProgressiveTo { get; private set; }
    public float AdsBlend;

    Hud hud = null!;
    CrosshairView crosshair = null!;
    public string BannerText = "";
    public float BannerTime;
    public Color BannerColor;

    public GameSession(Func<TrainingMode> factory) => this.factory = factory;

    /// <summary>Drill preview (DrillPreview): the simulated player plays the drill in a sub-viewport. No input, no mouse
    /// capture, no sound, no stats / telemetry / Rewind, and the run loops instead of showing results. Set before the
    /// session enters the tree.</summary>
    public bool Demo { get; init; }
    /// <summary>Free play (the drill preview's FREE PLAY): no clock and no score on the HUD, nothing saved (stats, telemetry,
    /// Rewind), and when the drill's time is up it starts over at once (no countdown, no results). Esc → pause → menu ends it.</summary>
    public bool FreePlay { get; init; }
    /// <summary>Free play: the next Restart is the automatic one at the end of the drill (skips the countdown).</summary>
    bool freePlayLoop;
    /// <summary>The preview's simulated player: the "pro" profile (exact flicks and corrections, no tremor, tight
    /// tracking and a full spray pull-down), so every drill is demonstrated with clean technique and no misses.
    /// In the peek drills it also holds its angle instead of pre-aiming at bots hidden behind cover;
    /// elsewhere (deathmatch, map and agent drills) it has to turn to find them.</summary>
    string DemoProfile => "pro" + (DemoHoldDrills.Contains(Mode.Key) ? ",hold=1" : "")
        + (Mode is FlickVariantMode { RegeneratingTargets: true } ? ",delay=0.02,kp=18,jitter=0" : "")
        // spray drills: hold each spray past the tier's minimum, so it counts and shows the hit banner
        + (Mode is SprayControlMode spray && weaponDef is { Rps: > 0 } wd
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $",burst={(spray.Required + 2) / wd.Rps:0.00}") : "");
    // Corner duels deliberately do NOT hold: their bot holds a known angle, so the demo pre-aims it before swinging.
    static readonly HashSet<string> DemoHoldDrills = new() { "peek", "peek_mix", "operator", "jumppeek", "jigglepeek" };

    /// <summary>Counter-Strafe preview: strafe A / D, and when the bot shows, tap the opposite key (the counter-strafe the
    /// drill teaches) so the simulated player shoots standing still.</summary>
    bool DemoStrafeKey(InputBinding k)
    {
        var v = Main.I.Valorant;
        if (Mode.Focus == null)
        {
            demoSeenAt = -1;
            demoRight = (int)(Now / 0.9f) % 2 == 0;
            return k == (demoRight ? v.KeyRight : v.KeyLeft);
        }
        if (demoSeenAt < 0) demoSeenAt = Now;
        return Now - demoSeenAt < 0.07f && k == (demoRight ? v.KeyLeft : v.KeyRight);
    }
    float demoSeenAt = -1;
    bool demoRight;

    /// <summary>Site Clear / Angle Clear preview: walk the bot navigation path from the spawn through the choke towards the site (keys
    /// steered relative to where the simulated player looks), and stand still to shoot while a defender is in sight.</summary>
    bool DemoWalkKey(InputBinding k)
    {
        if (Mode.Map is not { } spot || Player.Dead || Mode.Focus != null) return false;
        var feet = new Vector3(View.Eye.X, feetY, View.Eye.Z);
        if (demoPath == null)
        {
            demoPathTask ??= Task.Run(() =>
            {
                var nav = BotNav.For($"{spot.Key}:{solid.Count}", solid, spot.StartFeet);
                var site = spot.Enemies.Length > 0 ? spot.Enemies.Aggregate(Vector3.Zero, (a, e) => a + e.Feet) / spot.Enemies.Length : spot.Choke;
                var path = nav.FindPath(spot.StartFeet, spot.Choke) ?? new List<Vector3> { spot.Choke };
                path.AddRange(nav.FindPath(spot.Choke, site) ?? new List<Vector3> { site });
                return path;
            });
            if (!demoPathTask.IsCompleted) return false;
            if (!demoPathTask.IsCompletedSuccessfully)
            {
                // Nav build failed (e.g. missing collision): .Result would rethrow every frame. Give up walking
                // this preview (stand still at the spawn) instead of faulting the demo loop.
                Log.Error($"Demo navigation failed: {demoPathTask.Exception?.GetBaseException().Message}");
                demoPathTask = null;
                demoPath = new List<Vector3> { spot.StartFeet };
                return false;
            }
            demoPath = demoPathTask.Result;
            demoIdx = 0;
        }
        while (demoIdx < demoPath.Count - 1 && Flat(demoPath[demoIdx] - feet) < 0.7f) demoIdx++;
        var to = demoPath[demoIdx] - feet;
        if (Flat(to) < 0.6f) return false; // arrived: hold the site
        float rel = Mathf.DegToRad(Mathf.Wrap(Mathf.RadToDeg(Mathf.Atan2(to.X, -to.Z)) - View.Yaw, -180f, 180f));
        float fwd = Mathf.Cos(rel), side = Mathf.Sin(rel);
        var v = Main.I.Valorant;
        return (k == v.KeyForward && fwd > 0.38f) || (k == v.KeyBack && fwd < -0.38f)
            || (k == v.KeyRight && side > 0.38f) || (k == v.KeyLeft && side < -0.38f);
    }
    static float Flat(Vector3 d) => new Vector2(d.X, d.Z).Length();

    /// <summary>Dev (map fixes): how wide the clear opening around a kill line is, probing parallel lines every 5 cm to
    /// the sides and up / down. A real angle is open well beyond a head's width; a hairline gap between boxes is not.</summary>
    string DevOpening(Vector3 a, Vector3 b)
    {
        var dir = (b - a).Normalized();
        var side = dir.Cross(Vector3.Up).Normalized();
        var up = side.Cross(dir).Normalized();
        float Span(Vector3 axis)
        {
            float lo = 0, hi = 0;
            for (float o = 0.05f; o <= 1.0f; o += 0.05f) { if (Collision.Blocked(a + axis * o, b + axis * o, solid)) break; hi = o; }
            for (float o = 0.05f; o <= 1.0f; o += 0.05f) { if (Collision.Blocked(a - axis * o, b - axis * o, solid)) break; lo = o; }
            return lo + hi;
        }
        float w = Span(side), h = Span(up);
        string flag = w < 0.3f || h < 0.3f ? "  <<< NARROW GAP" : "";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"| opening {w:0.00} m wide, {h:0.00} m tall{flag}");
    }

    /// <summary>Flash Dodge preview: on the flash cue, react, turn the pop well off-screen, wait for it to pop, turn back.
    /// About one flash in five is left on purpose, so both outcomes show. True while it owns the view (no aiming).</summary>
    bool DemoFlashTurn(FlashDodgeMode fd)
    {
        if (fd.FlashIncoming is { } pop)
        {
            if (demoFlashAt < 0)
            {
                demoFlashAt = Now;
                demoDodge = Rng.NextDouble() < 0.8;
                demoTurnFrom = View.Yaw;
                var d = pop - View.Eye;
                float popYaw = Mathf.RadToDeg(Mathf.Atan2(d.X, -d.Z));
                float off = Mathf.Wrap(popYaw - View.Yaw, -180f, 180f);
                demoTurnBy = (off >= 0 ? -1 : 1) * (115f + (float)Rng.NextDouble() * 25f); // away from the flash
                demoBackAt = -1;
            }
        }
        else if (demoFlashAt >= 0 && demoBackAt < 0) demoBackAt = Now + 0.15f; // popped: turn back shortly after
        if (demoFlashAt < 0) return false;
        if (!demoDodge)
        {
            if (demoBackAt >= 0 && Now > demoBackAt + 0.4f) demoFlashAt = -1; // this one was taken on purpose
            return false;
        }
        if (demoBackAt >= 0 && Now >= demoBackAt + 0.28f) { demoFlashAt = -1; return false; } // back on the angle: the sim aims again
        float t = Now - demoFlashAt - 0.24f; // reaction to the audio cue
        float away = demoBackAt < 0 || Now < demoBackAt ? Mathf.Clamp(t / 0.16f, 0, 1) : 1 - Mathf.Clamp((Now - demoBackAt) / 0.28f, 0, 1);
        float e = 1 - (1 - away) * (1 - away);
        View.Yaw = demoTurnFrom + demoTurnBy * e;
        UpdateCamera();
        return true;
    }
    float demoFlashAt = -1, demoBackAt = -1, demoTurnFrom, demoTurnBy;
    bool demoMagEmpty;
    bool demoDodge;
    List<Vector3>? demoPath;
    Task<List<Vector3>>? demoPathTask;
    int demoIdx;

    static GameSession? active;

    public override void _Ready()
    {
        if (!Demo) active = this; // a preview never owns the shared session state (3D toggle, time scale)
        // HUD layer (crosshair under the blind overlay, HUD on top)
        var layer = new CanvasLayer { Layer = 5 };
        AddChild(layer);
        adsSight = new AdsSight(); // the gun's hologram sight outline, under the crosshair (AdsSession.cs)
        layer.AddChild(adsSight);
        crosshair = new CrosshairView { Profile = Main.I.Valorant.Crosshair };
        layer.AddChild(crosshair);
        Blind = new BlindOverlay();
        layer.AddChild(Blind);
        hud = new Hud(this);
        layer.AddChild(hud);
        // Store/cover captures only: keep the real rendered world and weapon, remove interface overlays.
        if (Main.I.Dev && CmdLine.Has("--cinematic"))
        {
            adsSight.Visible = false;
            crosshair.Visible = false;
            hud.Visible = false;
        }

        if (Main.I.Dev && OnFinished == null && !Demo) DevRoutineArgs();
        Restart();
    }

    /// <summary>
    /// Dev-only Lock-In hooks for single drills (a routine sets these itself): "--tier-override N" plays at tier N,
    /// "--adaptive [start level]" runs the adaptive staircase (start = the session tier), "--ease S" eases the bots for
    /// the last S seconds.
    /// </summary>
    void DevRoutineArgs()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var num = System.Globalization.NumberStyles.Float;
        if (int.TryParse(ArgAfter("--tier-override"), out var to)) TierOverride = Math.Clamp(to, 0, 4);
        if (OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).Contains("--adaptive"))
            Adaptive = new Staircase(float.TryParse(ArgAfter("--adaptive"), num, inv, out var sl) ? sl : Tier);
        if (float.TryParse(ArgAfter("--ease"), num, inv, out var ease)) EaseLastSeconds = ease;
        if (TierOverride != null || Adaptive != null || EaseLastSeconds > 0)
            Log.Info($"[dev] session tier {Tier}{(Adaptive != null ? $", adaptive from {Adaptive.Level:0.0}" : "")}{(EaseLastSeconds > 0 ? $", ease last {EaseLastSeconds:0} s" : "")}");
    }

    static bool SameBoxes(List<Box> a, List<Box> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].Min != b[i].Min || a[i].Max != b[i].Max) return false;
        return true;
    }

    public void Restart()
    {
        SaveInterruptedSensitivityTrace();
        World?.QueueFree();

        if (ComparisonSeed is { } seed) Rng = new Random(seed);
        Mode = factory();
        if (!Demo) Main.I.LastModeKey = Mode.Key; // bug reports say which drill ran last
        playedTier = Math.Clamp(TierOverride ?? Mode.PreferredTier ?? Main.I.Tier, 0, 4); // lock the run's difficulty
        ProgressiveFrom = ProgressiveTo = null;
        Mode.Attach(this); // ExtraSolids / Map below already follow the session tier
        CoachSuspended = WarmupSession || (CanToggleWarmup && Main.I.Settings.UnscoredWarmup);
        if (Adaptive is { Trials: > 0 } stair) Adaptive = stair.Fresh(); // a restarted run adapts from the start level again
        TrialSens = SessionSens; // null unless a routine (warm-up sens shifter) set one
        SensSection = SensitivityProfiles.For(Mode);
        // Sticky found sens: with the search enabled, a previously found candidate for this section is the
        // playing sensitivity even in drills where the search itself cannot run (tracking, movement, …) —
        // otherwise closing and reopening the app silently falls back to the VALORANT sensitivity.
        if (TrialSens == null && !Demo && SensComparisonTrial == null && Mode.Key is not ("sensfinder" or "xhairfinder")
            && SavedSearchCandidate() is { } sticky)
            TrialSens = sticky;
        SensSearch = null;
        Live = null; // recreated below with fresh telemetry: otherwise old dedupe IDs block all new evidence (free-play)
        loggedSearchEvidence = -1;
        TrialCrosshair = null;
        ForcedScope = null;
        Mover = new Mover();
        WireMover(); // movement events / dev scripts for the new run (MovementSession.cs)
        Player.Reset();
        Now = 0;
        smokes.Clear();
        Record = null;
        Review = null;
        frameDx = frameDy = 0;
        lastFrameT = -99f;
        lastStopCount = 0;
        hasFocusPrev = false; lastFocusId = 0;
        ResetTransientInput();
        wasReloading = false;
        BannerTime = 0;
        slotAmmo.Clear(); // every run starts with full magazines
        AdsBlend = 0;
        abilityInHand = false; // agent drills: the gun is in hand (AbilitySession.cs)
        View.Zoom = View.VisualZoom = 1;
        View.RecoilPitch = View.RecoilYaw = 0;

        // The range's extra boxes are listed once: the Rewind records exactly what was built (some depend on the tier).
        var extras = Mode.Map == null ? Mode.ExtraSolids.ToList() : new List<Box>();
        string? mapKey = Mode.Map?.Key;
        int quality = Main.I.Settings.Quality;
        bool reuseEnv = envRoot != null && IsInstanceValid(envRoot) && door == null
            && envMapKey == mapKey && envQuality == quality && envExtras != null && SameBoxes(envExtras, extras);
        if (reuseEnv)
        {
            solid = envSolid!;
            door = null;
        }
        else
        {
            if (envRoot != null && IsInstanceValid(envRoot)) envRoot.QueueFree();
            var built = Mode.Map != null
                ? Environments.BuildMap(Mode.Map, quality)
                : Environments.BuildRange(extras, quality);
            envRoot = built.Root;
            AddChild(envRoot);
            solid = built.Solid;
            envMapKey = mapKey;
            envQuality = quality;
            envExtras = extras.ToList();
            envSolid = built.Solid;
            door = built.Door;
        }
        // Fall state belongs to this world and run, never to the map/session that was just replaced.
        lastSafeFeet = null;
        safeCheckT = 0f;
        mapBottom = float.NaN;
        FallRescues = 0;
        // Lotus' stone door: its boxes sit at the end of the list and are rewritten every frame. Register them
        // over the whole sweep once (the broadphase grid is cached per list and never rebuilt), then shrink them.
        doorStart = -1;
        GeometryVersion = 0;
        navDoorStep = 0;
        WorldPrompt = null;
        if (door != null)
        {
            doorStart = solid.Count;
            for (int i = 0; i < door.BoxCount; i++) solid.Add(door.SweptBounds);
            Collision.Warm(solid);
            door.BuildBoxes(doorBoxes, new Vector3(0f, -100f, 0f));
            for (int i = 0; i < door.BoxCount; i++) solid[doorStart + i] = doorBoxes[i];
            doorWasTurning = false;
            doorNoise = 0f;
        }

        World = new Node3D { Name = "ModeWorld" };
        AddChild(World);
        ResetGuide();
        Effects.Root = World;
        Effects.Prewarm();
        if (Mode is BotMode) BotCharacter.Prewarm(World, Enemy, Main.I.Settings.Outlines, Mode.StartFeet + new Vector3(0, -3f, -4f));

        if (cam == null || !IsInstanceValid(cam))
        {
            cam = new Camera3D { Fov = PlayerView.HipHFov, KeepAspect = Camera3D.KeepAspectEnum.Width, Near = 0.03f, Far = 400f, Current = true };
            AddChild(cam);
        }

        var chosenWeapon = Mode.SelectedWeapon;
        Equip(Weapons.Get(chosenWeapon));

        GetViewport().Disable3D = Mode.Is2D;
        Telemetry = new RunTelemetry
        {
            Mode = Mode.Key, Tier = Tier, Sens = CurrentSens, SensSection = SensSection, Dpi = Main.I.Settings.Dpi,
            Weapon = chosenWeapon.ToString(), Map = Mode.Map?.Key ?? "range", When = DateTime.Now,
            ZoomSensMult = ZoomSensMultFor(Weapons.Get(chosenWeapon)),
            Comparison = SensComparisonTrial,
            TrackFeedback = Mode.SimKind == "track",
        };
        feedbackCounter = !Demo && !CoachSuspended ? new TrainingFeedbackCounter(TrainingFeedbackCounter.Tracks(Telemetry)) : null;
        // The coach during the run (Analysis/LiveCoach): never in a preview; every drill with a gun or a reaction test.
        // The sensitivity search needs the same live evidence even when the coach cues are off, so the coach is
        // created for it too — with cues silenced — otherwise the search never receives data and the Valorant sens stays on.
        lastRecordedSens = Telemetry.Sens;
        bool liveCues = GuidedPractice || Main.I.Settings.LiveCoach;
        bool searchWanted = Main.I.Settings.LiveSensitivityEnabled && CanSearchSensitivity;
        // In suspended sessions (routines / unscored warm-up) the coach may still be created for the search
        // alone (cues silenced) so the search works in every exercise, playlist step and routine step that
        // does not externally shift the sensitivity; telemetry is then recorded only for that evidence.
        bool wantLive = !Demo && SensComparisonTrial == null && Mode.Key is not ("sensfinder" or "xhairfinder")
            && ((liveCues && !CoachSuspended) || searchWanted);
        Live = wantLive ? new Analysis.LiveCoach(Telemetry, Mode.Key, Mode.Movement)
            { CoachTipsEnabled = liveCues && !CoachSuspended } : null;
        if (Main.I.Settings.LiveSensitivityEnabled && CanSearchSensitivity) StartSensitivitySearch();
        replay = Demo || CoachSuspended ? null : StartReplay(extras); // before Begin: it spawns the first bots / targets
        Mode.Begin(this);
        if (Main.I.Dev && !Demo) DevAdsArgs(); // --force-ads (AdsSession.cs)
        if (Demo && Mode.Key == "counterstrafe") Mover.KeyOverride = DemoStrafeKey;
        if (Demo && Mode is PeekDuelMode duel)
        {
            Mover.KeyOverride = key =>
            {
                if (!duel.DemoCanSwing) return View.Eye.X > 0.52f && key == Main.I.Valorant.KeyLeft;
                // Out until the head is actually visible, then stop: the sim shoots from a planted stance, not mid-swing.
                if (Mode.Focus is { } f && LineOfSight(View.Eye, f.Point)) return false;
                return View.Eye.X < 4.4f && key == Main.I.Valorant.KeyRight;
            };
        }
        if (Demo && Mode.Key is "siteclear" or "angleclear") { demoPath = null; demoPathTask = null; Mover.KeyOverride = DemoWalkKey; }
        Respawn(Mode.StartFeet, Mode.StartYaw);
        Blind.Reset();
        bool straightIn = Demo || freePlayLoop; // the preview and free play's own loop get straight to it (no countdown splash)
        freePlayLoop = false;
        Countdown = straightIn ? 0f : 3f;
        State = straightIn ? St.Running : St.Countdown;
        // Re-apply the frame pacing: pausing or showing the results screen caps the app at the menu rate, and a
        // Restart from either of them (Play again / R, pause-menu Restart, warm-up toggle, free-play loop) used to
        // inherit that 60 fps cap for the whole next run until the player paused and resumed.
        if (!Demo && IsInsideTree()) Main.I.ApplyFps();
        LockMouse();
        UpdateCamera();
    }

    // ---------------- input ----------------

    public void LockMouse()
    {
        // Captured mode reads raw device counts on Windows; there is no warp spike to skip.
        if (!Main.I.Dev && !Demo) Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    void ResetTransientInput() { fireHeld = firePressedEdge = fireTap = adsHeld = false; Keybinds.EndFrame(); }

    /// <summary>Freeze bots, effects and timers while paused / on the results screen.</summary>
    void SetWorldRunning(bool on)
    {
        if (World != null && IsInstanceValid(World)) World.ProcessMode = on ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
    }

    public override void _Input(InputEvent e)
    {
        if (Demo) return; // the preview popup owns the keyboard and mouse
        Keybinds.Observe(e); // wheel notches count as "held" for one frame (wheel-bound jump / crouch / abilities)
        if (e is InputEventMouseMotion m)
        {
            if (State is St.Countdown or St.Running && Input.MouseMode == Input.MouseModeEnum.Captured)
            {
                // Raw counts (Godot uses Windows raw input while captured). ScreenRelative ignores stretch scaling.
                View.Look(m.ScreenRelative, CurrentSens, ZoomSensMultFor(weaponDef));
                StampMove(m.ScreenRelative); // reaction tests: movement onset (ReactionInput.cs)
                frameDx += m.ScreenRelative.X;
                frameDy += m.ScreenRelative.Y;
                UpdateCamera();
            }
            return;
        }
        // Esc always pauses / resumes / leaves the results (never a VALORANT bind); R restarts from the results screen.
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (k.Keycode == Key.Escape)
            {
                if (State is St.Countdown or St.Running) Pause();
                else if (State == St.Paused)
                {
                    if (hud.CloseOptions()) GetViewport().SetInputAsHandled();
                    else Resume();
                }
                else if (State == St.Results) Main.I.ShowMenu();
                return;
            }
            if (k.Keycode == Key.R && State == St.Results) { Restart(); return; }
        }
        if (State is St.Countdown or St.Running) OnBindEvent(e, Main.I.Valorant.Binds);
    }

    /// <summary>
    /// The player's VALORANT binds for fire, alt fire (ADS / scope), reload and jump: keys, mouse buttons or wheel notches,
    /// both bind slots. Each action checks the event on its own, so one key bound to several actions triggers all of them.
    /// </summary>
    void OnBindEvent(InputEvent e, Keybinds binds)
    {
        bool wheel = e is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight };
        int fire = binds.Match(e, GameAction.Fire);
        if (fire > 0)
        {
            if (!fireHeld) { firePressedEdge = true; StampFire(); }
            if (wheel) fireTap = true; else fireHeld = true; // a wheel notch is a one-frame trigger pull
        }
        else if (fire < 0) fireHeld = binds.IsDown(GameAction.Fire, real: true); // the other bind may still be held

        int ads = binds.Match(e, GameAction.AltFire);
        if (ads != 0) OnAdsButton(ads > 0, wheel, binds);

        if (binds.Pressed(e, GameAction.EquipPrimary))
        {
            if (CanSwapRifle) SwapRifle();
            else if (CanSwitchWeapon) EquipSlot(1);
        }
        if (binds.Pressed(e, GameAction.EquipSecondary) && CanSwitchWeapon) EquipSlot(2);
        if (binds.Pressed(e, GameAction.EquipMelee) && CanSwitchWeapon) EquipSlot(3);
        if (binds.Pressed(e, GameAction.Reload) && State == St.Running && Gun != null && !Mode.EffectiveInfiniteAmmo)
            Gun.StartReload(Mode.EffectiveInfiniteReserve);
        // Wheel notches have no hold: queue the jump (key / mouse-button jumps are polled by the Mover).
        if (wheel && State == St.Running && binds.Pressed(e, GameAction.Jump)) Mover.QueueJump();
    }

    /// <summary>1 / 2 / 3 slots: the run's big gun, a sidearm and the knife. No switching while the drill is a 2D game,
    /// during the results, with an agent ability in hand or when a weapon-specific drill owns its gun (see
    /// <see cref="TrainingMode.WeaponSlots"/>).</summary>
    public bool CanSwitchWeapon => !Demo && Mode.WeaponSlots && !Mode.Is2D && weaponDef != null && Gun != null
        && cam != null && IsInstanceValid(cam) && !abilityInHand && !Player.Dead
        && (State == St.Countdown || State == St.Running);

    /// <summary>Slot 1: the run's gun, or the player's primary rifle when the drill's gun is a sidearm / the knife.</summary>
    public WeaponKind PrimarySlot => Weapons.Get(Mode.SelectedWeapon) is { Class: WeaponClass.Sidearm or WeaponClass.Melee }
        ? Main.I.PrimaryRifle : Mode.SelectedWeapon;

    /// <summary>Slot 2: the drill's own sidearm when it has one, otherwise the Classic.</summary>
    public WeaponKind SidearmSlot => Weapons.Get(Mode.SelectedWeapon) is { Class: WeaponClass.Sidearm }
        ? Mode.SelectedWeapon : WeaponKind.Classic;

    /// <summary>Equip primary swaps Vandal ↔ Phantom on rifle drills: during the countdown (a run is played with one gun,
    /// so its stats stay comparable) or any time in free play. The choice is kept as the primary rifle (Settings).</summary>
    public bool CanSwapRifle => !Demo && !abilityInHand && !Player.Dead && (Mode.RifleSelectable || Mode.WeaponSlots)
        && weaponDef?.Kind is WeaponKind.Vandal or WeaponKind.Phantom
        && (State == St.Countdown || (FreePlay && State == St.Running));

    void SwapRifle()
    {
        var next = weaponDef!.Kind == WeaponKind.Vandal ? WeaponKind.Phantom : WeaponKind.Vandal;
        Main.I.Settings.PrimaryRifle = next == WeaponKind.Phantom ? 1 : 0;
        Main.I.Settings.Save();
        if (ChangeWeapon(next)) Banner(next == WeaponKind.Phantom ? "PHANTOM" : "VANDAL", UiTheme.Teal);
    }

    void EquipSlot(int slot)
    {
        var kind = slot switch { 1 => PrimarySlot, 2 => SidearmSlot, _ => WeaponKind.Knife };
        if (kind == weaponDef?.Kind) return;
        if (!ChangeWeapon(kind)) return;
        string name = Weapons.Get(kind)?.Name.ToUpperInvariant() ?? kind.ToString().ToUpperInvariant();
        Banner(Loc.T(name), UiTheme.Teal);
    }

    /// <summary>Swaps the gun keeping the magazine each weapon had: 1 / 2 / 3 must never hand out a free reload.</summary>
    bool ChangeWeapon(WeaponKind kind)
    {
        if (Weapons.Get(kind) == null || weaponDef?.Kind == kind) return false;
        if (Gun != null && weaponDef != null) slotAmmo[weaponDef.Kind] = (Gun.Ammo, Gun.Reserve);
        SwitchWeapon(kind);
        if (weaponDef?.Kind != kind) return false; // the switch was refused (no camera / 2D drill)
        if (Gun != null && slotAmmo.TryGetValue(kind, out var kept))
        {
            Gun.Ammo = Math.Clamp(kept.Ammo, 0, Gun.Def.Mag);
            Gun.Reserve = Math.Max(0, kept.Reserve);
        }
        return true;
    }

    void OnAdsButton(bool pressed, bool wheel, Keybinds binds)
    {
        if (Gun == null || weaponDef!.Zoom <= 1f) return;
        // VALORANT: rifles aim down sights while held; snipers follow "Sniper scope input" (hold / toggle). A wheel notch
        // can't be held, so it always toggles.
        bool hold = (!weaponDef.Sniper || Main.I.Valorant.HoldToScope) && !wheel;
        if (!pressed) { if (hold) adsHeld = binds.IsDown(GameAction.AltFire, real: true); return; } // releases always count, even while paused
        if (State == St.Running) adsHeld = hold || !adsHeld;
    }

    public void Pause()
    {
        ResetTransientInput(); // releases can be missed while paused / unfocused
        SetWorldRunning(false);
        resumeTo = State;
        State = St.Paused;
        Main.I.ApplyFps(); // a paused drill renders at the menu rate
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    public void ToggleWarmup()
    {
        if (!CanToggleWarmup) return;
        var settings = Main.I.Settings;
        settings.UnscoredWarmup = !CoachSuspended;
        settings.Save();
        Restart();
    }

    public override void _ExitTree()
    {
        SaveInterruptedSensitivityTrace();
        // A results-screen "Practise" button starts the next session before this one is freed: leave its state alone.
        if (active != this) return;
        active = null;
        if (GetViewport() is { } vp) vp.Disable3D = false;
        Engine.TimeScale = 1; // dev --sftimescale, if the drill was left mid-run
    }

    void SaveInterruptedSensitivityTrace()
    {
        if (Demo || Main.I?.SavesData != true || State == St.Results ||
            Telemetry == null || Telemetry.Frames.Count == 0) return;
        try
        {
            Telemetry.Duration = Now;
            Event("run_interrupted");
            Telemetry.Save(Paths.DataSubDir("sensitivity-partial"), keep: -1);
        }
        catch (Exception ex) { Log.Error($"Saving interrupted sensitivity trace failed: {ex.Message}"); }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut && State is St.Countdown or St.Running && !Main.I.Dev && !Demo) Pause();
    }

    public void Resume()
    {
        State = resumeTo;
        Main.I.ApplyFps(); // back to the in-game rate
        if (State == St.Running && Mode is ReactionGameMode game) game.ResumeTrial();
        ResetTransientInput(); // a stale click must never fire on resume
        SetWorldRunning(true);
        LockMouse();
    }

    // ---------------- frame ----------------

    public override void _Process(double delta)
    {
        float dt = Mathf.Min((float)delta, 0.05f);
        if (BannerTime > 0) BannerTime -= dt;

        switch (State)
        {
            case St.Countdown:
                int before = (int)Mathf.Ceil(Countdown);
                Countdown -= dt;
                if ((int)Mathf.Ceil(Countdown) != before) Play2D(Countdown <= 0 ? "go" : "tick");
                if (Countdown <= 0) State = St.Running;
                firePressedEdge = fireTap = false;
                frameDx = frameDy = 0; // looking around during the countdown isn't part of the first recorded frame
                break;
            case St.Running:
                RunFrame(dt);
                break;
        }
        if (State != St.Running) { WorldPrompt = null; nearDoor = false; }
        if (Main.I.Dev && !Demo) DevKeybindTick(); // --keybind-test (KeybindTest.cs)

        UpdateCamera();
        UpdateGuide(); // the guide's route to the nearest enemy (GuideSession.cs)
        UpdateAdsVisuals(); // crosshair mode, scope, sight outline, viewmodel aim pose (AdsSession.cs)
        if (Main.I.Dev && DevShot is { Length: > 0 } shotPath && !devShotDone)
        {
            devShotT += dt;
            if (devShotT >= DevShotDelay)
            {
                devShotDone = true;
                var img = GetViewport().GetTexture().GetImage();
                if (img != null && !img.IsEmpty())
                {
                    img.SaveJpg(shotPath, 0.82f);
                    GD.Print($"[shot] {shotPath} {img.GetWidth()}x{img.GetHeight()}");
                }
            }
        }
        crosshair.Profile = TrialCrosshair ?? CaValAim.Valorant.CrosshairCode.Effective;
        // SpreadNow is the complete cone (first shot + firing + movement). Feed each crosshair channel its own component:
        // previously movement was applied once through MoveError and a second time as part of FiringErrorPx.
        float movementErrorDeg = Mode.Movement && weaponDef != null ? Mover.MovementErrorDeg(weaponDef) : 0f;
        crosshair.MovementErrorPx = DegToPx(movementErrorDeg);
        // Firing-only error beyond the aimed first-shot error (CurrentError already accounts for ADS).
        crosshair.FiringErrorPx = Gun != null && weaponDef != null
            ? DegToPx(Mathf.Max(0, Gun.SpreadNow - movementErrorDeg - (Gun.Scoped ? weaponDef.FirstShotAds : weaponDef.FirstShotHip))) : 0;
        // VALORANT rests firing-error lines at the weapon's minimum error unless the profile overrides it with its offset ("m").
        crosshair.MinErrorPx = Gun != null && weaponDef != null ? DegToPx(Gun.Scoped ? weaponDef.FirstShotAds : weaponDef.FirstShotHip) : 0;
        if (viewmodel != null)
        {
            viewmodel.SetReload(Gun != null && Gun.Reloading ? 1f - Gun.ReloadLeft / weaponDef!.Reload : -1f);
            viewmodel.SetMotion(Mover.Speed, Mover.Crouching);
        }
        Keybinds.EndFrame(); // wheel notches seen before this frame were polled by it
    }

    // Dev-only (--dev --autofire): hold the trigger 2.6 s, release 1.2 s, repeat — for scripted tests of sprays.
    static readonly bool DevAutoFire = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).Contains("--autofire");
    static readonly string? SimProfile = ArgAfter("--simaim");
    /// <summary>Dev-only "--duration N" shortens timed runs for automated tests.</summary>
    float RunDuration => DurationOverride ?? (Main.I.Dev && float.TryParse(ArgAfter("--duration"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : Mode.Duration);
    CaValAim.Analysis.SimAim? Sim => Demo ? sim ??= new CaValAim.Analysis.SimAim(DemoProfile, Mode.Key, Mode.SimKind, Tier)
        : Main.I.Dev && SimProfile != null ? sim ??= new CaValAim.Analysis.SimAim(SimProfile, Mode.Key, Mode.SimKind) : null;
    CaValAim.Analysis.SimAim? sim;

    /// <summary>Dev-only "--pause-at N": opens the pause menu N seconds into the run (layout screenshots).</summary>
    static readonly float? DevPauseAt = float.TryParse(ArgAfter("--pause-at"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pa) ? pa : null;
    bool devPaused;

    /// <summary>Dev-only "--shot path" saves the rendered viewport after --shot-delay seconds (reliable Vulkan capture).</summary>
    static readonly string? DevShot = ArgAfter("--shot");
    static readonly float DevShotDelay = float.TryParse(ArgAfter("--shot-delay"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sd) ? sd : 2.5f;
    float devShotT;
    bool devShotDone;

    void RunFrame(float dt)
    {
        Now += dt;
        if (Main.I.Dev && SensSearch == null && CmdLine.Has("--live-sens-test") && CanSearchSensitivity) StartSensitivitySearch();
        if (Main.I.Dev && !Demo && DevPauseAt is { } pauseAt && Now >= pauseAt && !devPaused) { devPaused = true; Pause(); return; }
        Mode.TickBanner(dt);
        UpdateDoor(dt);

        if (Mode.Movement && !Player.Dead) MovePlayer(dt); // dead = waiting to respawn (no moving or shooting)

        // Weapon
        if (Gun != null && !Mode.Is2D) UpdateAds(dt); // aim / scope, raise and zoom (AdsSession.cs)

        // Dev profiling (--envtweak nobots): skip the drill's AI/tick entirely, not just its visuals.
        if (!EnvDev.Has("nobots")) Mode.Update(dt);

        // The simulated player runs AFTER the world update: it aims at where the targets are NOW and the bullet is
        // resolved in the same frame, so a target that moved, expired or respawned is never shot at a stale position.
        if (Demo && Mode is FlashDodgeMode flashDrill && DemoFlashTurn(flashDrill)) { fireHeld = false; }
        else if (Sim is { } simAim)
        {
            // Simulated player: the drill preview, or dev runs (validation of the aim coach / sens finder without a human).
            bool demoMayFire = !Demo || (Mode.DemoMayFire && (!Mode.Movement || Mover.Speed <= Mover.AccurateMax));
            var (counts, held, pressed) = simAim.Next(dt, Now, View, Mode.Focus, CurrentSens, demoMayFire, ZoomSensMultFor(weaponDef));
            View.Look(counts, CurrentSens, ZoomSensMultFor(weaponDef));
            frameDx += counts.X; frameDy += counts.Y;
            if (pressed && !fireHeld) firePressedEdge = true;
            fireHeld = held;
            if (Demo && weaponDef is { Sniper: true } && Gun != null)
            {
                // Operator preview: scope in whenever the gun is ready, and only fire scoped (like a player would)
                adsHeld = !Gun.Reloading && Gun.EquipLeft <= 0;
                if (!Gun.Scoped) { fireHeld = false; firePressedEdge = false; }
            }
            // Spray preview: every spray starts on a full magazine (the drill counts sprays of its tier's length only), and a
            // spray that empties the magazine ends there (no auto-reload cutting into the next spray)
            if (Demo && Mode is SprayControlMode && Gun != null)
            {
                if (Gun.Ammo <= 0) demoMagEmpty = true;
                if (!held) demoMagEmpty = false; // the simulated player let go: the next spray may start
                if (demoMagEmpty) { fireHeld = false; firePressedEdge = false; }
                if (!fireHeld && !Gun.Reloading && Gun.Ammo < weaponDef!.Mag) Gun.Ammo = weaponDef.Mag;
            }
            // Demonstrate the technique, not just the aim: never take the drill's bait shot, and stop before firing
            // (a moving / airborne shot is both inaccurate and the habit these drills exist to remove).
            if (Demo && !demoMayFire) { fireHeld = false; firePressedEdge = false; }
        }
        else if (Main.I.Dev && DevAutoFire && !Demo)
        {
            bool hold = Now % 3.8f < 2.6f;
            if (hold && !fireHeld) firePressedEdge = true;
            fireHeld = hold;
        }

        if (Gun != null && !Mode.Is2D)
        {
            bool wasScoped = Gun.Scoped;
            bool gunInHand = !Player.Dead && !abilityInHand; // an ability in hand owns mouse 1 (AbilitySession.cs)
            bool trigger = Mode.SingleClick ? firePressedEdge || fireTap : fireHeld || fireTap;
            var shots = Gun.Tick(Now, dt, View, Mover, Rng, trigger && gunInHand, (firePressedEdge || fireTap) && gunInHand,
                Mode.EffectiveInfiniteAmmo, Mode.EffectiveInfiniteReserve, Mode.Movement);
            foreach (var (dir, accurate) in shots) Bullet(dir, accurate);
            if (shots.Count > 0)
            {
                if (weaponDef!.Melee) Play2D("tick", 0.5f, 0.55f + (float)Rng.NextDouble() * 0.1f); // knife swing
                else
                {
                    // Pitch follows the gun class a little, so the four CC0 gunshots read differently per weapon.
                    float pitch = weaponDef.Class switch { WeaponClass.Smg => 1.12f, WeaponClass.Heavy => 0.9f, WeaponClass.Shotgun => 0.82f, _ => 1f };
                    Play2D(Weapons.SoundOf(weaponDef.Kind), 0.55f, pitch * (1f + ((float)Rng.NextDouble() - 0.5f) * 0.05f));
                }
                if (weaponDef.Kind == WeaponKind.Operator) GetTree().CreateTimer(0.45).Timeout += () => Play2D("bolt", 0.7f);
            }
            if (Gun.Reloading && !wasReloading) Play2D(weaponDef!.Family == WeaponKind.Sheriff ? "reload_pistol" : "reload_rifle", 0.6f, weaponDef.Family == WeaponKind.Operator ? 0.75f : 1f);
            wasReloading = Gun.Reloading;
            if (wasScoped && !Gun.Scoped && weaponDef!.Sniper) adsHeld = false;
        }
        else if (Mode.Is2D && firePressedEdge)
        {
            Mode.OnBullet(View.Eye, View.Forward, true);
        }
        else if (Mode.SingleClick && (firePressedEdge || fireTap))
        {
            // Aim-trainer clicking scores the actual pointer ray without the range weapon's error cone.
            Bullet(View.Forward, true);
        }
        firePressedEdge = false;
        fireTap = false;

        if (!CoachSuspended)
        {
            RecordFrame();
            feedbackCounter?.Update(Telemetry);
        }
        else if (SensSearch is { Active: true }) RecordFrame(); // search evidence only; the run still saves as warm-up
        UpdateLiveCoach();
        if (Main.I.Dev && Adaptive != null && Mode.SupportsAdaptive && (int)(Now / 10f) != (int)((Now - dt) / 10f))
            Log.Info($"[adapt] t={Now:0} {Adaptive}"); // dev: the staircase every 10 s
        // A keybind test owns its run (KeybindTest.cs): the drill's clock or kill target must not end it mid-check;
        // the test quits by itself with its failure count.
        if (!DevKeybindTest && ((HasTimeLimit && Now >= RunDuration) || Mode.Done)) Finish();
    }

    /// <summary>Angular offset (deg) of a world point from the crosshair: +yaw = right, +pitch = above.</summary>
    (float Yaw, float Pitch) OffsetFromCrosshair(Vector3 p)
    {
        var d = (p - View.Eye).Normalized();
        float yaw = Mathf.RadToDeg(Mathf.Atan2(d.X, -d.Z)), pitch = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(d.Y, -1, 1)));
        return (Mathf.Wrap(yaw - View.ViewYaw, -180f, 180f), pitch - View.ViewPitch);
    }

    float AngularRadius(Vector3 p, float r) => Mathf.RadToDeg(Mathf.Atan2(r, Mathf.Max(0.1f, View.Eye.DistanceTo(p))));

    float lastRecordedSens;
    float lastFrameT = -99f;

    void RecordFrame()
    {
        // Telemetry is analysed at a uniform 240 Hz (Dsp.Fs): at uncapped frame rates (>240 fps) recording every
        // frame only adds allocations and trig to the hot loop (frame-time jitter = input latency variance).
        // Mouse counts keep accumulating into the next recorded sample, so nothing is lost.
        if (Now - lastFrameT < 1f / 240f) return;
        lastFrameT = Now;
        if (Mode.Key is not ("sensfinder" or "xhairfinder") && CurrentSens != lastRecordedSens)
        {
            Telemetry.Events.Add(new TelemetryEvent(Now, "sens_changed", lastRecordedSens, CurrentSens));
            lastRecordedSens = CurrentSens;
        }
        var f = new FrameSample { T = Now, Yaw = View.ViewYaw, Pitch = View.ViewPitch, Dx = frameDx, Dy = frameDy, Speed = Mover.Speed, MoveX = Mover.InputStrafe };
        frameDx = frameDy = 0;
        if (!Mode.Is2D && Mode.Focus is { } focus)
        {
            var (fy, fp) = OffsetFromCrosshair(focus.Point);
            f.FocusId = focus.Id; f.FocusYaw = fy; f.FocusPitch = fp; f.FocusRadius = AngularRadius(focus.Point, focus.Radius);
            var p = focus.Point;
            float worldYaw = Mathf.RadToDeg(Mathf.Atan2(p.X - View.Eye.X, -(p.Z - View.Eye.Z)));
            if (hasFocusPrev && f.FocusId == lastFocusId)
            {
                float dt = Now - lastFocusT;
                if (dt > 1e-4f && dt < 0.5f)
                {
                    var vel = (p - lastFocusPos) / dt;
                    float y = Mathf.DegToRad(View.ViewYaw);
                    f.TargetVx = vel.Dot(new Vector3(Mathf.Cos(y), 0, Mathf.Sin(y)));
                    float dy = Mathf.PosMod(worldYaw - lastFocusYaw + 180f, 360f) - 180f;
                    f.TargetYawRate = dy / dt;
                }
            }
            lastFocusPos = p; lastFocusYaw = worldYaw; lastFocusT = Now; lastFocusId = f.FocusId; hasFocusPrev = true;
        }
        else
        {
            hasFocusPrev = false; lastFocusId = 0;
        }
        if (Mode is ReactionGameMode game && game.AngularFocus is { } angular)
        {
            f.FocusId = angular.Id; f.FocusYaw = angular.Error.X; f.FocusPitch = angular.Error.Y; f.FocusRadius = angular.Radius;
        }
        byte flags = 0;
        if (fireHeld) flags |= (byte)FrameFlags.Firing;
        if (Gun?.Scoped == true) flags |= (byte)FrameFlags.Ads;
        if (!Mode.Movement || Mover.Accurate) flags |= (byte)FrameFlags.Accurate;
        if (Mover.Crouching) flags |= (byte)FrameFlags.Crouch;
        if (Blind.FullyBlind) flags |= (byte)FrameFlags.Blind;
        if (!Player.Dead) flags |= (byte)FrameFlags.Alive;
        if (!Mover.Grounded) flags |= (byte)FrameFlags.Airborne;
        f.Flags = flags;
        Telemetry.Frames.Add(f);
        replay?.Frame(this, Now, viewmodel != null && viewmodel.Visible); // 3D Rewind (60 Hz, never throws)

        // Stops (counter-strafe vs release) for the movement coach.
        int stopCount = Mover.StopTimesMs.Count;
        if (stopCount != lastStopCount)
        {
            if (stopCount > lastStopCount) Event("stop", Mover.LastStopMs, Mover.LastStopWasCounter ? 1 : 0);
            lastStopCount = stopCount;
        }
    }

    public void Event(string kind, float a = 0, float b = 0)
    {
        if (!CoachSuspended || SensSearch is { Active: true }) Telemetry.Events.Add(new TelemetryEvent(Now, kind, a, b));
    }

    void Bullet(Vector3 dir, bool accurate)
    {
        // Snapshot the focus BEFORE the mode reacts (a hit may respawn the target).
        var focus = Mode.Focus;
        Mode.LastShotZone = HitZone.None;
        var eye = View.Eye;
        float wall = Collision.FirstHit(eye, dir, solid, out int wi);
        // The knife only reaches 2.5 m: modes clip their hits to BulletWallDist.
        bool melee = weaponDef?.Melee == true;
        BulletWallDist = melee ? Mathf.Min(wall, weaponDef!.Range) : wall;
        float hitMode = Mode.OnBullet(eye, dir, accurate);
        var zone = Mode.LastShotZone != HitZone.None ? Mode.LastShotZone
            : float.IsPositiveInfinity(hitMode) ? HitZone.None : HitZone.Body;
        RecordShot(focus, eye, dir, zone, accurate);
        float end = Mathf.Min(Mathf.Min(hitMode, wall), 80f);
        if (melee) { replay?.PlayerShot(Now, Telemetry.Shots.Count - 1, eye + dir * Mathf.Min(end, weaponDef!.Range), Vector3.Zero); return; }
        var muzzle = viewmodel?.MuzzleWorld ?? eye + dir * 0.6f;
        Effects.Tracer(muzzle, eye + dir * end);
        if (hitMode < wall && hitMode < 80f && Mode is not BotMode) Effects.BodyHit(eye + dir * hitMode, Enemy, false);
        var wallNormal = Vector3.Zero;
        if (wall < hitMode && wall < 80f)
        {
            var p = eye + dir * wall;
            wallNormal = solid[wi].NormalAt(p);
            Effects.Impact(p, wallNormal, new Color(0.5f, 0.5f, 0.5f));
        }
        replay?.PlayerShot(Now, Telemetry.Shots.Count - 1, eye + dir * end, wallNormal);
    }

    public void RecordAimClick(AimFocus focus, bool hit) =>
        RecordShot(focus, View.Eye, View.Forward, hit ? HitZone.Body : HitZone.None, accurate: true);

    void RecordShot(AimFocus? focus, Vector3 eye, Vector3 dir, HitZone zone, bool accurate)
    {
        if (zone == HitZone.None && focus != null && Mode.Key != "sensfinder") Play2D("miss", .46f);
        if (CoachSuspended && SensSearch is not { Active: true }) return;
        var shot = new ShotSample
        {
            T = Now, Yaw = Mathf.RadToDeg(Mathf.Atan2(dir.X, -dir.Z)), Pitch = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(dir.Y, -1, 1))),
            Zone = (sbyte)zone,
            Speed = Mover.Speed, Accurate = accurate, Sensitivity = CurrentSens,
        };
        if (focus is { } fc)
        {
            var d = (fc.Point - eye).Normalized();
            float fyaw = Mathf.RadToDeg(Mathf.Atan2(d.X, -d.Z)), fpitch = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(d.Y, -1, 1)));
            shot.FocusId = fc.Id;
            shot.ErrYaw = Mathf.Wrap(shot.Yaw - fyaw, -180f, 180f);
            shot.ErrPitch = shot.Pitch - fpitch;
            shot.FocusRadius = AngularRadius(fc.Point, fc.Radius);
        }
        Telemetry.Shots.Add(shot);
    }

    /// <summary>Lotus' stone door: turn it, rewrite its collision boxes, play the grinding stone and show the
    /// button prompt when the player stands by the frame.</summary>
    void UpdateDoor(float dt)
    {
        WorldPrompt = null;
        nearDoor = false;
        if (door == null || doorStart < 0) { useWasHeld = false; return; }

        door.Advance(dt);
        var feet = new Vector3(View.Eye.X, feetY, View.Eye.Z);
        // While it turns, the wing yields around the player so the real pass-through window is usable; once it
        // stops, the door is solid again (only the box the body is inside is dropped, as a safety net).
        door.BuildBoxes(doorBoxes, feet, door.Turning ? 0.55f : 0.04f);
        for (int i = 0; i < door.BoxCount; i++) solid[doorStart + i] = doorBoxes[i];
        int step = Mathf.FloorToInt(Mathf.Abs(door.Angle) / (Mathf.Pi / 12f)); // one nav revision per 15°
        if (step != navDoorStep || door.Turning != doorWasTurning)
        {
            navDoorStep = step;
            GeometryVersion++;
        }

        if (door.Turning)
        {
            if ((doorNoise -= dt) <= 0f)
            {
                doorNoise = 1.35f;
                SoundAt("stone_turn", door.Position + new Vector3(0f, 1f, 0f), 60f, 0.6f, 0.85f);
            }
        }
        else if (doorWasTurning) SoundAt("stone_stop", door.Position + new Vector3(0f, 1f, 0f), 60f, 0.6f, 1f);
        doorWasTurning = door.Turning;

        // F (GameAction.Use) on either button: polled so dev movement scripts can press it too.
        bool useHeld = Main.I.Valorant.Binds.IsDown(GameAction.Use);
        bool usePressed = useHeld && !useWasHeld;
        useWasHeld = useHeld;
        if (Player.Dead) return;

        var chest = feet + new Vector3(0f, 1.25f, 0f);
        nearDoor = chest.DistanceTo(door.ButtonA) < 2.6f || chest.DistanceTo(door.ButtonB) < 2.6f;
        if (DevDoorLog && (devDoorT -= dt) <= 0f)
        {
            devDoorT = 0.5f;
            GD.Print($"[door] t={Now:0.0} angle={Mathf.RadToDeg(door.Angle):0} turning={door.Turning} near={nearDoor} feet=({feet.X:0.00},{feet.Y:0.00},{feet.Z:0.00})");
        }
        if (!nearDoor) return;
        if (usePressed && door.Toggle())
        {
            SoundAt("stone_start", door.Position + new Vector3(0f, 1.25f, 0f), 50f, 0.6f, 0.9f);
            Banner(Loc.Spanish ? "PUERTA GIRANDO" : "DOOR TURNING", UiTheme.Teal);
        }
        string key = Main.I.Valorant.Binds.Short(GameAction.Use);
        WorldPrompt = door.Turning
            ? (Loc.Spanish ? "La puerta gira 180° (10 s)…" : "The door is turning 180° (10 s)…")
            : (Loc.Spanish ? $"{key} — Girar la puerta" : $"{key} — Turn the door");
    }

    void MovePlayer(float dt)
    {
        // Keys → velocity (ground / air control), jump, crouch-jump, wall sliding, gravity, ceiling, landing (MovementBody.cs).
        var feet = new Vector3(View.Eye.X, feetY, View.Eye.Z);
        bool wasOnRope = Mover.OnRope;
        Mover.Step(dt, View.Yaw, Main.I.Valorant, ref feet, solid, Mode.Map?.Rope);
        if (!wasOnRope && Mover.OnRope && Mode.Map?.Rope is { } line)
            SoundAt("rope", line.Base + new Vector3(0f, 1f, 0f), 40f, 0.6f, 1f);
        feetY = feet.Y;
        if (DevRopeLog && (devRopeT -= dt) <= 0f)
        {
            devRopeT = 0.5f;
            GD.Print($"[rope] t={Now:0.0} on={Mover.OnRope} feet=({feet.X:0.00},{feet.Y:0.00},{feet.Z:0.00}) base={Mode.Map?.Rope?.Base}");
        }
        // Stairs: the body is already on the step; the camera eases up/down over ~0.2 s (Mover.CamStepOffset).
        View.Eye = new Vector3(feet.X, feetY + Mover.EyeHeight + Mover.CamStepOffset, feet.Z);
        // Safety net for a hole in a real map's collision: never fall through the world. The body is put back on the
        // last floor it stood on safely (no death, no lost round) as soon as it drops clearly below the map's underside
        // or 20 m below that floor.
        if (Mode.Map != null && !Player.Dead) GuardFall(feet, dt);
        OwnFootsteps(dt); // running footsteps (MovementSession.cs)
    }

    Vector3? lastSafeFeet;
    float safeCheckT, mapBottom = float.NaN;
    /// <summary>The live coach of this run (null when it is off, in previews and in the sens / crosshair finders).</summary>
    public Analysis.LiveCoach? Live { get; private set; }

    /// <summary>Times the fall guard put the player back on the map this run (dev logs, the coach ignores those seconds).</summary>
    public int FallRescues { get; private set; }

    /// <summary>Below the map underside or 20 m below the last safe floor (the spawn until one is sampled).</summary>
    internal static float FallLimit(float mapBottom, Vector3? safeFeet, Vector3 startFeet) =>
        Mathf.Min(mapBottom - 4f, (safeFeet?.Y ?? startFeet.Y) - 20f);

    void GuardFall(Vector3 feet, float dt)
    {
        if (float.IsNaN(mapBottom)) mapBottom = Collision.Bottom(solid);
        if (Mover.Grounded)
        {
            if ((safeCheckT -= dt) <= 0f)
            {
                safeCheckT = 0.25f;
                if (SpawnSafety.Standable(feet, solid, _ => -1)) lastSafeFeet = feet;
            }
            return;
        }
        float limit = FallLimit(mapBottom, lastSafeFeet, Mode.StartFeet);
        if (feet.Y > limit) return;
        var back = lastSafeFeet ?? SpawnSafety.Resolve(Mode.StartFeet, solid);
        FallRescues++;
        Log.Info($"[fall] {Mode.Key} {Mode.Map?.Key}: fell below the map at ({feet.X:0.0}, {feet.Y:0.0}, {feet.Z:0.0}); back to ({back.X:0.0}, {back.Y:0.0}, {back.Z:0.0})");
        Mover.ResetMotion();
        TeleportPlayer(back);
        Banner("BACK ON THE MAP", UiTheme.Warn);
    }

    void UpdateCamera()
    {
        if (cam == null) return;
        cam.Position = View.Eye;
        cam.RotationDegrees = new Vector3(View.ViewPitch, -View.ViewYaw, 0);
        cam.Fov = View.HFov;
    }

    float DegToPx(float deg)
    {
        var size = GetViewport().GetVisibleRect().Size;
        float vfov = 2f * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(View.HFov / 2f)) / (size.X / size.Y));
        return size.Y / 2f * Mathf.Tan(Mathf.DegToRad(deg)) / Mathf.Tan(vfov / 2f);
    }

    void Finish()
    {
        if (Demo) { Restart(); return; } // the preview loops: no results, no stats, no telemetry
        State = St.Results;
        Main.I.ApplyFps();
        ResetTransientInput();
        SetWorldRunning(false);
        Input.MouseMode = Input.MouseModeEnum.Visible;
        var app = Main.I;
        PrevBest = app.Stats.Best(Mode.Key, Tier);
        Record = Mode.MakeRecord(Telemetry.Sens);
        Record.PracticeRank = !CoachSuspended && Record.Badge < 0;
        Record.SensSection = SensSection;
        Record.Warmup = CoachSuspended;
        // Aim coach: metrics for this run + a review of what went wrong and how to fix it.
        Telemetry.Duration = Now;
        Telemetry.Replay = replay?.Finish(Now); // the 3D Rewind's data: in memory now, saved next to the .vtt below
        replay = null;
        if (!CoachSuspended) try
        {
            Record.Metrics = Coach.Summarize(Telemetry);
            Record.Metrics["run.weapon"] = (float)Mode.SelectedWeapon;
            Record.Metrics["run.recoil"] = Gun?.RecoilOn == true ? 1 : 0;
            Review = Coach.ReviewRun(Telemetry, Record.Metrics, Tier, feedbackCounter?.Snapshot());
        }
        catch (Exception ex) { GD.PushWarning($"Coach failed: {ex.Message}"); }
        else if (WarmupSession)
        {
            Record.Metrics = new();
            if (Mode is TrackingMode || Mode.SimKind == "track") Record.Metrics["track.ontarget"] = Mode.Accuracy * 100;
            if (Mode is FlickMode && Mode.KillTimes.Count > 0)
                Record.Metrics["flick.ttk_ms"] = Dsp.Median(Mode.KillTimes);
        }
        if (!CoachSuspended)
        {
            Record.Metrics ??= new();
            Review ??= Coach.CompleteReview(Telemetry, new RunReview { Metrics = Record.Metrics }, feedbackCounter?.Snapshot());
            var points = Review.Feedback!;
            Record.Badge = Record.PracticeRank ? points.PracticeRank() : Math.Clamp(Record.Badge, 0, 4);
            Record.Metrics["training.earned"] = points.Earned;
            Record.Metrics["training.lost"] = points.Lost;
        }
        foreach (var (key, value) in Mode.ExtraMetrics())
        {
            Record.Metrics ??= new();
            Record.Metrics[key] = value;
        }
        bool adaptive = Mode.SupportsAdaptive && Adaptive != null;
        if (adaptive)
        {
            // Lock-In calibration drills: the level held at the target hit rate (Threshold; the final level if too few trials).
            var st = Adaptive!;
            Record.Metrics ??= new();
            Record.Metrics["adapt.level"] = st.Threshold >= 0 ? st.Threshold : st.Level;
            Record.Metrics["adapt.start"] = st.StartLevel;
            Record.Metrics["adapt.target"] = st.TargetHitRate;
            Record.Metrics["adapt.hitrate"] = st.HitRate;
            Record.Metrics["adapt.trials"] = st.Trials;
            Log.Info($"[adapt] {Mode.Key}: start {st.StartLevel:0.00} -> {st}");
        }
        if (app.SavesData && !CoachSuspended)
        {
            // Written on a worker: ≈1.5 MB for 60 s at 600 FPS, ≈20 MB for a full Sens Finder run. This run's telemetry
            // is never touched again (Restart makes a new one) and the record already carries its metrics.
            var tel = Telemetry;
            var review = Review;
            try
            {
                string dir = RunTelemetry.Dir;
                string file = tel.FileIn(dir);
                Record.TelemetryFile = file;
                Record.CoachFile = CoachArchive.FileFor(file);
                bool sensitivityExperiment = tel.Comparison != null || SensSearch != null || Mode.Key == "sensfinder";
                if (sensitivityExperiment) tel.Save(dir, keep: -1);
                Task.Run(() =>
                {
                    try { if (!sensitivityExperiment) tel.Save(dir, keep: -1); }
                    catch (Exception e) { Log.Error($"Saving telemetry failed: {e.Message}"); }
                    try
                    {
                        if (review != null) CoachArchive.Save(tel, review, file, keep: -1);
                    }
                    catch (Exception e) { Log.Error($"Saving the coach archive failed: {e.Message}"); }
                });
            }
            catch (Exception ex) { Log.Error($"Preparing telemetry archive failed: {ex.Message}"); }
        }
        else if (!CoachSuspended && TelemetryOut != null) { try { Telemetry.Save(TelemetryOut, keep: 500); } catch { } }
        // Automated/dev runs never touch the user's stats; adaptive runs' scores aren't comparable with fixed-tier runs.
        if (app.SavesData && KeepInStats && !adaptive && !FreePlay && SensSearch == null && !CoachSuspended)
        {
            app.Stats.Runs.Add(Record);
            app.Stats.Save();
        }
        if (FreePlay) { freePlayLoop = true; Restart(); return; } // archive each completed cycle before continuing
        ApplyProgressive();
        if (OnFinished == null) StartAiReview();
        if (OnFinished is { } done) { OnFinished = null; done(this); } // routine: next step instead of the results screen
    }

    void StartAiReview()
    {
        if (Review == null || Review.Issues.Count == 0 || !NimCoach.ShouldAnalyze(Main.I.Settings)) return;
        var review = Review;
        var run = Telemetry;
        review.AiPending = true;
        AiRevision++;
        var request = NimCoach.BuildRequest(run, review);
        Task.Run(async () =>
        {
            var fetch = await NimCoach.FetchAsync(request).ConfigureAwait(false);
            Callable.From(() =>
            {
                if (State != St.Results || Review != review) return;
                var response = fetch.Error.Length > 0
                    ? new NimCoachResponse(null, fetch.Error, fetch.Seconds)
                    : NimCoach.ValidateResponse(fetch.Content, review, fetch.Seconds);
                review.AiPending = false;
                review.Ai = response.Analysis;
                review.AiError = response.Error;
                AiRevision++;
            }).CallDeferred();
        });
    }

    /// <summary>
    /// Progressive difficulty (Settings): a scored run that beats the personal best by a clear margin or lands a high
    /// accuracy raises the tier one step; a run far below the best or with very low accuracy lowers it. Locked to the
    /// tier that was played, so the results still describe the run as it happened. Warm-up / overridden / adaptive runs
    /// and drills without a score never move the tier.
    /// </summary>
    void ApplyProgressive()
    {
        var st = Main.I.Settings;
        if (!st.ProgressiveDifficulty || Record == null || !Mode.ShowScore || OnFinished != null) return;
        if (TierOverride != null || Adaptive != null || !KeepInStats || SensSearch != null || CoachSuspended || Now < 8f) return;
        int played = Tier;
        int score = Record.Score;
        float acc = Record.Accuracy;
        bool first = PrevBest < 0;
        bool strong = false, weak = false;
        if (Record.Shots >= 12)
        {
            strong = acc >= 0.60f;
            weak = acc <= 0.22f;
        }
        if (!first && PrevBest > 0 && score > 0)
        {
            if (score >= PrevBest * 1.10f) strong = true;
            if (score <= PrevBest * 0.62f) weak = true;
        }
        if (strong == weak) return; // neither fired, or both did: don't guess
        int next = Math.Clamp(played + (strong ? 1 : -1), 0, Difficulty.Tiers.Length - 1);
        if (next == played) return;
        st.Tier = next;
        st.Save();
        ProgressiveFrom = played;
        ProgressiveTo = next;
        Log.Info($"[progressive] {Mode.Key} {Difficulty.Get(played).Name} -> {Difficulty.Get(next).Name} " +
                 $"(score {score}, best {PrevBest}, acc {acc * 100:0}%)");
    }

    // ---- routine hooks (warm-up); set before the session enters the tree ----
    /// <summary>Run length in seconds instead of the mode's own (also set by the dev --duration switch).</summary>
    public float? DurationOverride { get; set; }
    /// <summary>Sensitivity applied at every (re)start of this session (warm-up sens shifter); null = the player's sens.</summary>
    public float? SessionSens { get; set; }
    /// <summary>False keeps the run out of stats.json (e.g. played at a shifted sens). Telemetry is still written.</summary>
    public bool KeepInStats { get; set; } = true;
    /// <summary>Routine mode: called once when the run ends (after it is recorded) instead of leaving the results screen up.</summary>
    public Action<GameSession>? OnFinished { get; set; }
    /// <summary>Routine: play this run at another tier (e.g. Main.I.Tier - 1 for the easy activation drills). null = Main.I.Tier.</summary>
    public int? TierOverride { get; set; }
    /// <summary>Routine: adapt difficulty to keep the hit rate near <see cref="Staircase.TargetHitRate"/> (null = normal
    /// fixed-tier run). Only modes with <see cref="TrainingMode.SupportsAdaptive"/> use it. Set a fresh one per run.</summary>
    public Staircase? Adaptive { get; set; }
    /// <summary>Routine: for the last N seconds of a timed run, bots get easier (deathmatch finisher). 0 = off.</summary>
    public float EaseLastSeconds { get; set; }
    /// <summary>Length of this timed run in seconds (the mode's own, a routine override or the dev --duration).</summary>
    public float RunLength => RunDuration;
    public bool HasTimeLimit => Mode.Timed || DurationOverride.HasValue;
    public float ClockSeconds => HasTimeLimit ? Mathf.Max(0, RunLength - Now) : Now;

    // ---------------- IGame ----------------

    public Target SpawnTarget(float radius)
    {
        var t = Target.Create(radius, Enemy);
        t.SpawnTime = Now;
        World.AddChild(t);
        replay?.TrackTarget(t, Now);
        return t;
    }

    public BotCharacter SpawnBot(Vector3 feet, bool crouched = false)
    {
        var b = BotCharacter.Create(Enemy, Main.I.Settings.Outlines);
        b.Crouched = crouched;
        b.SpawnTime = Now;
        World.AddChild(b);
        // Map bots stand on real floor too (an authored spot can sit inside a regenerated slab or wall).
        if (Mode.Map != null && solid.Count > 0)
        {
            var safe = SpawnSafety.Resolve(feet, solid, out bool ok);
            if (ok) feet = safe;
        }
        b.Feet = feet;
        replay?.TrackBot(b, Now);
        return b;
    }

    // ---------------- 3D Rewind recording (Game/Replay) ----------------

    /// <summary>The current run's Rewind recorder; null when the run writes no telemetry or has no 3D replay.</summary>
    ReplayRecorder? replay;

    /// <summary>A recorder for every 3D run (kept in memory for the results-screen Rewind; saved next to the .vtt only when the
    /// run saves telemetry), unless the drill has no 3D replay (2D drills, Sens / Crosshair Finder). <paramref name="extras"/>: the range boxes exactly as built.</summary>
    ReplayRecorder? StartReplay(List<Box> extras)
    {
        try
        {
            var support = ReplayFile.SupportFor(Mode.Key);
            if (Mode.Is2D || support == ReplaySupport.None) return null;
            var st = Main.I.Settings;
            var h = new ReplayHeader
            {
                Mode = Mode.Key, MapKey = Mode.Map?.Key ?? "range",
                MapHash = Mode.Map != null ? ReplayFile.MapHashOf(Mode.Map) : ReplayFile.MapHashOf(extras),
                ExtraSolids = extras.Select(b => new[] { b.Min.X, b.Min.Y, b.Min.Z, b.Max.X, b.Max.Y, b.Max.Z }).ToArray(),
                Weapon = Mode.SelectedWeapon.ToString(), EnemyColor = Enemy.ToHtml(), Outlines = st.Outlines, TargetStyle = st.TargetStyle,
                Viewmodel = st.ViewModel, LeftHanded = st.LeftHandedWeapon, Support = support, AppVersion = AppInfo.Version,
            };
            return new ReplayRecorder(h, () => Now);
        }
        catch (Exception e) { GD.PushWarning($"Rewind recording off: {e.Message}"); return null; }
    }

    public FlashOrb SpawnOrb(Color color)
    {
        var o = FlashOrb.Create(color);
        World.AddChild(o);
        return o;
    }

    public void Despawn(Node node) { if (IsInstanceValid(node)) node.QueueFree(); }

    public void Sound(string name, float vol = 1f, float pitch = 1f) => Play2D(name, vol, pitch);

    public void SoundAt(string name, Vector3 pos, float maxRange = 40f, float floor = 0.45f, float vol = 1f)
    {
        if (!Demo) Sfx.I.PlayAt(name, pos, View.Eye, maxRange, floor, vol);
    }

    /// <summary>Every game sound goes through here: a preview is silent (the menu's own clicks still play).</summary>
    void Play2D(string name, float vol = 1f, float pitch = 1f)
    {
        if (!Demo) Sfx.I.Play(name, vol, pitch);
    }

    public void DamagePlayer(float dmg, Vector3 from)
    {
        if (Player.Dead || Now < Player.ProtectedUntil) return;
        if (Player.Absorb?.Invoke(dmg, from) == true) return; // agent drills: a shield / dodge took this hit
        Player.Damage(dmg, from, Now);
        Play2D("damage", 0.8f);
        if (Player.Dead)
        {
            Event("died");
            if (Main.I.Dev) Log.Info(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[died] {Mode.Key} {Mode.Map?.Key} t={Now:0.0} eye=({View.Eye.X:0.00},{View.Eye.Y:0.00},{View.Eye.Z:0.00}) yaw={View.Yaw:0} shot from ({from.X:0.00},{from.Y:0.00},{from.Z:0.00}) {DevOpening(from, View.Eye)}"));
            Play2D("death");
            Mode.OnPlayerDied();
        }
    }

    public void Banner(string text, Color color)
    {
        BannerText = text;
        BannerColor = color;
        BannerTime = 1.4f;
    }

    /// <summary>Dev-only "--campos x,y,z,yaw[,pitch]" (world metres, degrees): every respawn puts the player there instead —
    /// screenshots of exact map spots (map fixes).</summary>
    static readonly float[]? DevCamPos = ArgAfter("--campos")?.Split(',')
        .Select(s => float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : float.NaN)
        .ToArray() is { Length: >= 4 } cp && cp.All(float.IsFinite) ? cp : null;

    public void Respawn(Vector3 feet, float yaw)
    {
        if (Main.I.Dev && !Demo && DevCamPos is { } cp) { feet = new Vector3(cp[0], cp[1], cp[2]); yaw = cp[3]; }
        Mover.ResetMotion();
        Mover.ResetBody();         // standing, no crouch-jump tuck
        // On a map: onto real, open floor inside the playable area (never inside a wall or under the map, SpawnSafety).
        if (Mode.Map is { } spot && !(Main.I.Dev && !Demo && DevCamPos != null))
        {
            var safe = SpawnSafety.Resolve(feet, solid, out bool ok, Modes.MapMode.PlayableTest(spot));
            if (Main.I.Dev && !Demo && (safe.DistanceTo(feet) > 0.05f || !ok))
                GD.Print($"[spawn] {spot.Key} {Mode.Key}: {(ok ? "moved" : "NO SAFE SPOT near")} ({feet.X:0.00},{feet.Y:0.00},{feet.Z:0.00}) -> ({safe.X:0.00},{safe.Y:0.00},{safe.Z:0.00})");
            feet = safe;
        }
        lastSafeFeet = null;
        Mover.Place(ref feet, solid); // onto the floor under the spawn (or falling from rest if there's none)
        feetY = feet.Y;
        View.Eye = feet + new Vector3(0, Mover.EyeHeight, 0);
        if (Main.I.Dev && !Demo)
            GD.Print($"[spawn] respawn feet={feet} eye={View.Eye} yaw={yaw} floor={Collision.Ground(feet, solid)}");
        View.Yaw = yaw;
        View.Pitch = Main.I.Dev && !Demo && DevCamPos is { Length: >= 5 } cpp ? cpp[4] : 0;
        View.RecoilPitch = View.RecoilYaw = 0;
        Gun?.ResetRecoil();
        Player.Reset();
        UpdateCamera();
    }

    public bool LineOfSight(Vector3 a, Vector3 b) => (smokes.Count == 0 || !SmokeVolume.Blocks(smokes, a, b, Now)) && !Collision.Blocked(a, b, solid);
    // Controller smokes / walls: vision blockers for LineOfSight (bullets ignore them). Restart() clears them.
    readonly List<SmokeVolume> smokes = new();
    public IReadOnlyList<SmokeVolume> Smokes => smokes;
    public void AddSmoke(SmokeVolume smoke) => smokes.Add(smoke);
    public void ClearSmokes() => smokes.Clear();
    public bool TriggerHeld => (fireHeld || fireTap) && State == St.Running;
    public bool FirePressed => firePressedEdge && State == St.Running;
    public float? TrialSens { get; set; }
    public string SensSection { get; private set; } = "";
    public float CurrentSens => TrialSens ?? Main.I.SensFor(SensSection);
    public Analysis.LiveSensitivity? SensSearch { get; private set; }
    /// <summary>An external sensitivity shift is in charge of this session (a routine sens-shifter step, a
    /// playlist task with a sens multiplier ≠ ×1, an A/B comparison round): the search must not fight it.
    /// A playlist ×1 step sets SessionSens to the plain sens, which is not a shift.</summary>
    bool SensShiftedExternally => SessionSens is { } ss
        && !SensLab.SameSens(ss, Main.I.SensFor(SensSection)) && !SensLab.SameSens(ss, Main.I.Sens);

    /// <summary>The search works in every drill context (any exercise, playlist, routine step, free play,
    /// tracking or movement drill) unless an external sens shift or an A/B comparison owns the session, or
    /// the drill has no measurable aim at all (the finders run their own search). Evidence quality is handled
    /// where it is collected: drills whose shots cannot measure aim simply produce no adjustments.</summary>
    public bool CanSearchSensitivity => !Demo && SensComparisonTrial == null && !SensShiftedExternally
        && SensitivityProfiles.Supports(SensSection)
        && Mode.Key is not ("sensfinder" or "xhairfinder");

    public void ToggleSensitivitySearch()
    {
        var settings = Main.I.Settings;
        settings.LiveSensitivityEnabled = !settings.LiveSensitivityEnabled;
        if (!settings.LiveSensitivityEnabled)
        {
            settings.LiveSensitivityValues?.Clear();
            if (SensSearch is { Active: true } search)
            {
                search.Stop();
                ChangeTrialSensitivity(null);
                Event("live_sens_stop", search.Candidate, search.Steps);
            }
        }
        else if (CanSearchSensitivity) StartSensitivitySearch();
        settings.Save();
    }

    /// <summary>The saved search candidate for this section, re-anchored to the current baseline/DPI, or null.
    /// The candidate is a physical sensitivity (cm/360), not a per-section preference: a candidate found in
    /// one section (e.g. Precision flicks) also applies in sections the search cannot run in (e.g. Tracking),
    /// instead of silently falling back to the VALORANT sensitivity there. The current section's own saved
    /// value wins; otherwise the least-clamped stored candidate is used.</summary>
    float? SavedSearchCandidate()
    {
        var st = Main.I.Settings;
        if (!st.LiveSensitivityEnabled) return null;
        float baseline = Main.I.SensFor(SensSection);
        if (st.LiveSensitivityValues?.GetValueOrDefault(SensSection) is { } own
            && own.TryResume(baseline, st.Dpi, out float ownCandidate))
            return ownCandidate;
        float? best = null;
        float bestDist = float.MaxValue;
        if (st.LiveSensitivityValues != null)
            foreach (var saved in st.LiveSensitivityValues.Values)
            {
                if (!saved.TryResume(baseline, st.Dpi, out float candidate)) continue;
                float dist = MathF.Abs(candidate - baseline) / baseline;
                if (dist < bestDist) { bestDist = dist; best = candidate; }
            }
        return best;
    }

    void StartSensitivitySearch()
    {
        if (!CanSearchSensitivity || !SensitivityProfiles.Valid(CurrentSens)) return;
        var st = Main.I.Settings;
        float baseline = Main.I.SensFor(SensSection);
        float? resume = SavedSearchCandidate();
        Live ??= new Analysis.LiveCoach(Telemetry, Mode.Key, Mode.Movement)
        { CoachTipsEnabled = GuidedPractice || Main.I.Settings.LiveCoach };
        SensSearch = new Analysis.LiveSensitivity(baseline, Now, resume);
        // Persist the (possibly re-anchored) starting point right away: closing the app before the first
        // adjustment must not lose the resumed candidate either.
        st.LiveSensitivityValues ??= new();
        st.LiveSensitivityValues[SensSection] = new SensitivitySearchValue(baseline, SensSearch.Candidate, st.Dpi);
        st.Save();
        // While the search is active the session always runs on the search's own candidate - never on the
        // Valorant/category fallback. The candidate starts at the resumed value (or the baseline, whose
        // anchor the search then modifies from there).
        if (Now == 0)
        {
            TrialSens = SensSearch.Candidate;
            Telemetry.Sens = lastRecordedSens = CurrentSens;
        }
        else ChangeTrialSensitivity(SensSearch.Candidate);
        Event("live_sens_start", baseline, CurrentSens);
    }

    void UpdateLiveCoach()
    {
        if (Live == null) return;
        Live.SensitivitySearchSince = SensSearch is { Active: true } active ? active.Since : null;
        Live.Tick(Now);
        if (SensSearch is not { Active: true } search || Live.SensitivityEvidence is not { } evidence) return;
        bool adjusted = search.TryAdjust(evidence, Now);
        if (Main.I.Dev && CmdLine.Has("--live-sens-test") && search.LastEvidence.At == evidence.At && evidence.At != loggedSearchEvidence)
        {
            loggedSearchEvidence = evidence.At;
            GD.Print($"[live-sens] window {evidence.Attempts} first shots / {evidence.Hits} hits / {evidence.Over} long / {evidence.Under} short");
        }
        if (!adjusted) return;
        ChangeTrialSensitivity(search.Candidate);
        var st = Main.I.Settings;
        if (st.LiveSensitivityEnabled)
        {
            st.LiveSensitivityValues ??= new();
            st.LiveSensitivityValues[SensSection] = new SensitivitySearchValue(search.Baseline, search.Candidate, Telemetry.Dpi);
            st.Save();
        }
        Event("live_sens_evidence", evidence.Over, evidence.Under);
        Event("live_sens_sample", evidence.Attempts, evidence.Hits);
        if (Main.I.Dev)
            GD.Print($"[live-sens] {evidence.Over} long / {evidence.Under} short; now {CurrentSens:0.0000}");
    }

    void ChangeTrialSensitivity(float? value)
    {
        float before = CurrentSens;
        TrialSens = value;
        if (before == CurrentSens) return;
        lastRecordedSens = CurrentSens;
        Event("sens_changed", before, CurrentSens);
    }
    float loggedSearchEvidence = -1;
    public CaValAim.Valorant.CrosshairSettings? TrialCrosshair { get; set; }
    /// <summary>Distance to the first wall along the bullet currently being processed.</summary>
    public float BulletWallDist { get; private set; } = float.PositiveInfinity;
    public string MapKey => Main.I.MapKey;
}
