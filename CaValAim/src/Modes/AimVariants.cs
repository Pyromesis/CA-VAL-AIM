using Godot;
using CaValAim.Core;
using CaValAim.Game;

namespace CaValAim.Modes;

/// <summary>The four aim families of the library (1.18): what each new drill trains.</summary>
public enum AimFamily { Flick, Track, Micro, Reflex }

/// <summary>Where flick / micro targets appear.</summary>
public enum AimPattern { Random, CenterOut, Horizontal, Vertical, Wide, Cluster, Ladder }

/// <summary>How a tracking target moves.</summary>
public enum TrackMotion { Strafe, Orbit, Bob, Figure8, Zigzag, Jump, Wander, Surge, Approach }

/// <summary>
/// One parameterised drill of the 60-drill aim set (15 per family). Distances in metres, angles in degrees, times in
/// seconds. Each family reads the fields it needs; the rest keep their defaults.
/// </summary>
public sealed record AimVariant(string Id, AimFamily Family, string Name, string Description)
{
    public string? NameEs { get; init; }
    public string? DescriptionEs { get; init; }
    public string DisplayName => Loc.Spanish && NameEs != null ? NameEs : Name;
    public string DisplayDescription => Loc.Spanish && DescriptionEs != null ? DescriptionEs : Description;
    // shared
    public float Radius { get; init; } = 0.14f;
    public float DistMin { get; init; } = 10f;
    public float DistMax { get; init; } = 14f;
    // flick / micro / reflex placement
    public AimPattern Pattern { get; init; } = AimPattern.Random;
    public int Count { get; init; } = 1;
    public float Yaw { get; init; } = 25f;
    public float PitchMin { get; init; } = -3f;
    public float PitchMax { get; init; } = 8f;
    public float MinAngle { get; init; } = 6f;
    /// <summary>Seconds a target stays before it counts as missed (0 = until hit).</summary>
    public float Life { get; init; }
    /// <summary>Sideways drift of flick / micro targets (m/s, 0 = still).</summary>
    public float Drift { get; init; }
    public float VerticalDrift { get; init; }
    public float DriftWidth { get; init; }
    public float ContactSeconds { get; init; }
    public float RegenDelay { get; init; }
    public float RegenSeconds { get; init; }
    public int HitsToClear { get; init; } = 1;
    public int Walls { get; init; }
    public bool SideStep { get; init; }
    public bool TapOnly { get; init; }
    // micro
    public float OffMin { get; init; } = 1.5f;
    public float OffMax { get; init; } = 5f;
    // tracking
    public TrackMotion Motion { get; init; } = TrackMotion.Strafe;
    public float Speed { get; init; } = 4f;
    public float TurnMin { get; init; } = 0.4f;
    public float TurnMax { get; init; } = 1.2f;
    public float StopChance { get; init; }
    public float Width { get; init; } = 6f;
    public float Height { get; init; } = 1.2f;
    // reflex
    public float DelayMin { get; init; } = 0.6f;
    public float DelayMax { get; init; } = 1.8f;
    public float Window { get; init; } = 0.6f;

    public string KeyBase => Family switch
    {
        AimFamily.Flick => "flickx", AimFamily.Track => "trackv", AimFamily.Micro => "microx", _ => "reflex",
    };

    public string Key => KeyBase + ":" + Id;

    public string? CategoryOverride { get; init; }
    internal bool SupportsAdaptiveClicking => Count == 1 && TapOnly && !SideStep && Drift == 0
        && VerticalDrift == 0 && ContactSeconds == 0 && !Id.StartsWith("sc-", StringComparison.Ordinal);

    internal float RadiusAt(float level, int tier) =>
        Math.Clamp(Radius * MathF.Pow(1.25f, tier - level), 0.035f, 0.8f);

    public string Category => CategoryOverride ?? (Family switch
    {
        AimFamily.Flick => "Flick", AimFamily.Track => "Tracking", AimFamily.Micro => "Micro", _ => "Reflex",
    });

    /// <summary>
    /// The same drill at a skill tier (0 Rookie … 4 Radiant). Authored numbers are the tier-2 baseline (Regular): lower
    /// tiers get bigger/slower targets, shorter flicks and longer windows; higher tiers get smaller/faster targets, wider
    /// flicks and tighter windows. Values are clamped so no tier can produce an unplayable drill.
    /// </summary>
    public AimVariant At(int tier)
    {
        // Named community scenarios have their own difficulty (Easy/Small/Hard).
        // A global rank must not silently alter their size, timing and speed.
        if (Id.StartsWith("sc-", StringComparison.Ordinal)) return this;
        // A coach-built drill is already sized to the player's own measurements.
        if (CaValAim.Analysis.CoachForge.IsForged(Id)) return this;
        tier = Math.Clamp(tier, 0, 4);
        float radiusMul = new[] { 1.42f, 1.18f, 1f, 0.84f, 0.70f }[tier];
        float distMul = new[] { 0.82f, 0.91f, 1f, 1.07f, 1.14f }[tier];
        float angleMul = new[] { 0.78f, 0.89f, 1f, 1.08f, 1.16f }[tier];
        float lifeMul = new[] { 1.40f, 1.18f, 1f, 0.84f, 0.70f }[tier];
        float speedMul = new[] { 0.62f, 0.81f, 1f, 1.13f, 1.26f }[tier];
        float windowMul = new[] { 1.45f, 1.22f, 1f, 0.82f, 0.68f }[tier];
        float offMul = new[] { 1.32f, 1.15f, 1f, 0.86f, 0.74f }[tier];

        float radius = Math.Clamp(Radius * radiusMul, 0.035f, 0.8f);
        float dmin = Math.Clamp(DistMin * distMul, 3f, 80f);
        float dmax = Math.Clamp(Math.Max(DistMax * distMul, dmin + 0.5f), 3.5f, 90f);
        float yaw = Math.Clamp(Yaw * angleMul, 1f, 170f);
        float offMin = Math.Clamp(OffMin * offMul, 0.2f, 14f);
        float offMax = Math.Clamp(Math.Max(OffMax * offMul, offMin + 0.1f), 0.3f, 18f);
        float speed = Math.Clamp(Speed * speedMul, 0.5f, 14f);
        float width = Math.Clamp(Width * (tier <= 1 ? 0.85f : tier >= 3 ? 1.12f : 1f), 1.5f, 30f);
        float height = Math.Clamp(Height * (tier <= 1 ? 0.8f : tier >= 3 ? 1.15f : 1f), 0.25f, 4f);
        float turnMin = Math.Clamp(TurnMin * (tier <= 1 ? 1.25f : tier >= 3 ? 0.82f : 1f), 0.12f, 4f);
        float turnMax = Math.Clamp(Math.Max(TurnMax * (tier <= 1 ? 1.25f : tier >= 3 ? 0.82f : 1f), turnMin + 0.05f), 0.2f, 6f);
        float delayMin = Math.Clamp(DelayMin * (tier <= 1 ? 1.2f : tier >= 3 ? 0.85f : 1f), 0.2f, 7f);
        float delayMax = Math.Clamp(Math.Max(DelayMax * (tier <= 1 ? 1.2f : tier >= 3 ? 0.85f : 1f), delayMin + 0.1f), 0.3f, 9f);

        return this with
        {
            Radius = radius,
            DistMin = dmin,
            DistMax = dmax,
            Yaw = yaw,
            MinAngle = Math.Clamp(MinAngle * angleMul, 0f, 120f),
            Life = Life > 0 ? Math.Clamp(Life * lifeMul, 0.25f, 12f) : 0f,
            Drift = Drift > 0 ? Math.Clamp(Drift * speedMul, 0.15f, 10f) : 0f,
            VerticalDrift = VerticalDrift * speedMul,
            OffMin = offMin,
            OffMax = offMax,
            Speed = speed,
            Width = width,
            Height = height,
            TurnMin = turnMin,
            TurnMax = turnMax,
            DelayMin = delayMin,
            DelayMax = delayMax,
            Window = Math.Clamp(Window * windowMul, 0.18f, 4f),
        };
    }

    public TrainingMode Create() => Family switch
    {
        _ when Walls > 0 || SideStep => new FlickVariantMode(this),
        AimFamily.Flick => new FlickVariantMode(this),
        AimFamily.Track => new TrackVariantMode(this),
        AimFamily.Micro => new MicroVariantMode(this),
        _ => new ReflexVariantMode(this),
    };
}

/// <summary>The 60-drill core set (15 per family) plus <see cref="ScenarioDrills"/>' reproductions of community
/// scenarios. Both are real drills: the core set is parameterised, the scenario set keeps the source task names.</summary>
public static class AimVariants
{
    static AimVariant F(string id, string name, string desc) => new(id, AimFamily.Flick, name, desc);
    static AimVariant T(string id, string name, string desc) => new(id, AimFamily.Track, name, desc);
    static AimVariant M(string id, string name, string desc) => new(id, AimFamily.Micro, name, desc);
    static AimVariant X(string id, string name, string desc) => new(id, AimFamily.Reflex, name, desc);

    public static readonly AimVariant[] Base =
    {
        F("sens-braking", "Sensitivity: braking", "Stop at each head and check whether you overshoot or stop short.")
            with { CategoryOverride = "Sensitivity", Walls = 1, TapOnly = true, Pattern = AimPattern.Horizontal, Yaw = 36, MinAngle = 12 },
        M("sens-fine", "Sensitivity: fine corrections", "Use tiny corrections. Keep the same sensitivity and aim for clean single clicks.")
            with { CategoryOverride = "Sensitivity", TapOnly = true, OffMin = 0.65f, OffMax = 2.1f, Radius = 0.11f },
        T("sens-smooth", "Sensitivity: steady tracking", "Follow the center smoothly and compare your time on target across rounds.")
            with { CategoryOverride = "Sensitivity", Speed = 2.8f, Radius = 0.26f, TurnMin = 0.85f, TurnMax = 1.5f },
        X("signal-near", "React to the signal", "Wait through a variable delay, then confirm the target before clicking.")
            with { TapOnly = true, Yaw = 5f, MinAngle = 0f, DelayMin = 0.8f, DelayMax = 3.2f, Window = 0.95f },
        X("signal-angle", "React and acquire", "Spot the target off center, move to it, and click within the window.")
            with { TapOnly = true, Yaw = 28f, MinAngle = 9f, DelayMin = 0.7f, DelayMax = 2.4f, Window = 1.05f },
        T("control-curves", "Tracking: curved control", "Follow the curve without breaking contact when it changes direction.")
            with { Motion = TrackMotion.Figure8, Radius = 0.23f, Speed = 3.5f, Width = 5f, Height = 0.9f },
        T("react-diagonal", "Tracking: diagonal reversals", "React to the direction change and settle back on the target.")
            with { Motion = TrackMotion.Zigzag, Radius = 0.26f, Speed = 4.4f, Width = 6f, TurnMin = 0.38f, TurnMax = 1.15f },

        // ---- flicking: distance, size, spread and pattern ----
        F("close", "Close Flicks", "Big targets at 5–7 m, 20–40° apart: fast, wide arm flicks.") with { Radius = 0.3f, DistMin = 5, DistMax = 7, Yaw = 40, MinAngle = 20 },
        F("mid", "Mid-range Flicks", "Head-size targets at 12–18 m, 8–25° away: the VALORANT duel distance.") with { DistMin = 12, DistMax = 18, Yaw = 25, MinAngle = 8 },
        F("long", "Long Flicks", "Heads at 30–45 m: small angles, tiny targets, precise stops.") with { DistMin = 30, DistMax = 45, Yaw = 12, PitchMin = -1, PitchMax = 4, MinAngle = 3 },
        F("wide", "Wide Flicks", "Targets up to 70° to either side: full-arm flicks, then stop dead.") with { Radius = 0.22f, Yaw = 70, MinAngle = 30 },
        F("behind", "Turn Flicks", "Targets up to 150° away, often behind you: turn, find, click.") with { Radius = 0.3f, Pattern = AimPattern.Wide, Yaw = 150, MinAngle = 60, DistMin = 8, DistMax = 10 },
        F("horizontal", "Head-line Flicks", "Every target sits at head height: horizontal flicks only, keep the crosshair level.") with { Pattern = AimPattern.Horizontal, Yaw = 35, MinAngle = 10 },
        F("vertical", "Vertical Flicks", "Targets above and below the crosshair: train the up and down flick.") with { Radius = 0.18f, Pattern = AimPattern.Vertical, PitchMin = -6, PitchMax = 22, MinAngle = 8 },
        F("centreout", "Centre-out Flicks", "Centre target, then a random one: flick out and back like Spidershot, head-size.") with { Pattern = AimPattern.CenterOut, Yaw = 30, MinAngle = 6 },
        F("triple", "Triple Flicks", "Three targets at once: shoot the nearest each time, no wasted path.") with { Count = 3, Radius = 0.2f, Yaw = 30, MinAngle = 5 },
        F("timed", "Timed Flicks", "Each head disappears after 0.9 s: commit to the flick.") with { Life = 0.9f, Yaw = 25, MinAngle = 8 },
        F("blitz", "Blitz Flicks", "Heads vanish after 0.6 s at 8–12 m: speed under pressure.") with { Life = 0.6f, DistMin = 8, DistMax = 12, Yaw = 20, MinAngle = 6 },
        F("drift", "Drifting Flicks", "Targets slide sideways at walking speed: flick to a moving head.") with { Drift = 2.5f, Yaw = 25, MinAngle = 8 },
        F("tiny", "Tiny Flicks", "Half-size heads (r 0.07 m) at 12–16 m: precision on arrival.") with { Radius = 0.07f, DistMin = 12, DistMax = 16, Yaw = 20, MinAngle = 6 },
        F("big", "Big Flicks", "Body-size targets: pure flick speed, no fine aim needed.") with { Radius = 0.45f, Yaw = 35, MinAngle = 12 },
        F("mixed", "Mixed-range Flicks", "Each head at a new distance from 6 to 40 m: adapt the flick to the size.") with { DistMin = 6, DistMax = 40, Yaw = 30, MinAngle = 6 },

        // ---- tracking: motion, speed and size ----
        T("slow", "Slow Strafe Track", "A large target walking A-D at 2.5 m/s: smooth, steady tracking.") with { Radius = 0.4f, Speed = 2.5f, TurnMin = 0.8f, TurnMax = 1.8f },
        T("fast", "Fast Strafe Track", "Knife-speed A-D (6.75 m/s) with quick reversals.") with { Radius = 0.3f, Speed = 6.75f, TurnMin = 0.3f, TurnMax = 0.8f },
        T("close", "Close Track", "A strafing target at 5 m: big angular speed, use the arm.") with { Radius = 0.3f, DistMin = 5, DistMax = 5, Speed = 5.4f, Width = 3.5f },
        T("long", "Long-range Track", "A small target strafing at 30 m: tiny, smooth corrections.") with { Radius = 0.25f, DistMin = 30, DistMax = 30, Speed = 5.4f, Width = 8 },
        T("stopgo", "Stop-and-go Track", "Strafes with frequent stops: stay on it when it plants its feet.") with { Radius = 0.3f, Speed = 5.4f, StopChance = 0.35f },
        T("orbit", "Orbit Track", "The target circles in front of you: track a curve, not a line.") with { Radius = 0.3f, Motion = TrackMotion.Orbit, Speed = 3.5f, Width = 3f },
        T("bob", "Bobbing Track", "Strafes while bobbing up and down: track on two axes.") with { Radius = 0.3f, Motion = TrackMotion.Bob, Speed = 4f, Height = 0.8f },
        T("figure8", "Figure-8 Track", "Traces a figure eight: constant change of direction on both axes.") with { Radius = 0.3f, Motion = TrackMotion.Figure8, Speed = 3f, Width = 3.5f, Height = 1.2f },
        T("zigzag", "Zigzag Track", "Diagonal zigzags: up-left, down-right, at random.") with { Radius = 0.3f, Motion = TrackMotion.Zigzag, Speed = 4.5f, TurnMin = 0.35f, TurnMax = 0.9f },
        T("jumper", "Jumper Track", "Strafes and jumps with VALORANT's jump arc, often.") with { Radius = 0.32f, Motion = TrackMotion.Jump, Speed = 5.4f, TurnMin = 0.5f, TurnMax = 1.1f },
        T("wander", "Wander Track", "Drifts in any direction and changes course smoothly.") with { Radius = 0.3f, Motion = TrackMotion.Wander, Speed = 3.5f },
        T("surge", "Surge Track", "Speeds up and slows down all the time: match its pace.") with { Radius = 0.3f, Motion = TrackMotion.Surge, Speed = 6.5f },
        T("approach", "Approach Track", "Strafes while walking toward you and back: the size keeps changing.") with { Radius = 0.3f, Motion = TrackMotion.Approach, DistMin = 5, DistMax = 20, Speed = 4.5f },
        T("tinyfast", "Tiny Fast Track", "A head-size target at full run speed: the hardest strafe.") with { Radius = 0.16f, Speed = 5.4f, TurnMin = 0.25f, TurnMax = 0.7f },
        T("wide", "Wide Track", "Strafes across a 24 m lane: long, even sweeps.") with { Radius = 0.3f, Speed = 5.4f, Width = 12f, TurnMin = 1.5f, TurnMax = 3f },

        // ---- micro-adjustment: offset, size and pattern ----
        M("tiny", "Micro Steps", "Real heads 0.5–2° from the last one: the smallest corrections.") with { OffMin = 0.5f, OffMax = 2f, DistMin = 12, DistMax = 16 },
        M("small", "Small Adjusts", "Heads 1–3° apart at 10–15 m: settle and click.") with { OffMin = 1f, OffMax = 3f },
        M("medium", "Medium Adjusts", "Heads 3–6° apart: the gap between a micro and a flick.") with { OffMin = 3f, OffMax = 6f },
        M("far", "Far Micro", "Heads at 30–40 m, 0.5–2° apart: pixel-level corrections.") with { OffMin = 0.5f, OffMax = 2f, DistMin = 30, DistMax = 40 },
        M("pinpoint", "Pinpoint", "Half-size heads (r 0.07 m), 1–3° apart: stop exactly on it.") with { Radius = 0.07f, OffMin = 1f, OffMax = 3f },
        M("line", "Head-line Micro", "Steps along a horizontal line at head height: tiny side-to-side corrections.") with { Pattern = AimPattern.Horizontal, OffMin = 1f, OffMax = 3f },
        M("ladder", "Ladder Micro", "Steps up and down a column: vertical micro-corrections.") with { Pattern = AimPattern.Ladder, OffMin = 0.8f, OffMax = 2.5f },
        M("cluster", "Cluster Micro", "Heads appear in a small patch around the centre, never far from the last.") with { Pattern = AimPattern.Cluster, OffMin = 0.8f, OffMax = 3f },
        M("drift", "Drifting Micro", "Each head slides slowly: correct onto a moving point.") with { OffMin = 1f, OffMax = 3f, Drift = 0.6f },
        M("timed", "Timed Micro", "Each head stays 0.8 s: small, decisive corrections.") with { OffMin = 1f, OffMax = 4f, Life = 0.8f },
        M("quick", "Quick Micro", "Each head stays 0.5 s, 0.5–2.5° away: precision at speed.") with { OffMin = 0.5f, OffMax = 2.5f, Life = 0.5f },
        M("close", "Close Micro", "Heads at 5–7 m, 2–5° apart: corrections at close range.") with { OffMin = 2f, OffMax = 5f, DistMin = 5, DistMax = 7 },
        M("mixed", "Mixed Micro", "0.5–6° steps at changing distances: read each correction.") with { OffMin = 0.5f, OffMax = 6f, DistMin = 8, DistMax = 30 },
        M("double", "Double Micro", "Two heads close together: tap one, correct to the other.") with { Count = 2, OffMin = 1f, OffMax = 3.5f },
        M("body", "Body-to-Head", "Heads appear 2–4° above where you are: the body-to-head correction.") with { Pattern = AimPattern.Ladder, OffMin = 2f, OffMax = 4f, PitchMin = 0f },

        // ---- reflex: delay, window, spread and size ----
        X("centre", "Centre Reflex", "A head pops right at the centre: pure reaction, no flick.") with { Yaw = 3, PitchMin = -1, PitchMax = 3, MinAngle = 0, Window = 0.6f },
        X("near", "Near Reflex", "Heads pop 3–10° away: react and make the small flick.") with { Yaw = 10, MinAngle = 3, Window = 0.7f },
        X("wide", "Wide Reflex", "Heads pop up to 40° away: spot, flick, click.") with { Yaw = 40, MinAngle = 12, Window = 1.0f },
        X("peripheral", "Peripheral Reflex", "Heads pop near the edge of the screen: react to what you see from the corner of your eye.") with { Yaw = 45, MinAngle = 30, PitchMin = -2, PitchMax = 10, Window = 1.0f },
        X("quick", "Quick Reflex", "Each head is up for 0.4 s only.") with { Yaw = 15, MinAngle = 4, Window = 0.4f },
        X("lightning", "Lightning Reflex", "0.3 s windows, close to the centre: the fastest reactions.") with { Yaw = 6, MinAngle = 1, Window = 0.3f },
        X("long", "Long-range Reflex", "Heads pop at 30–40 m: react to a tiny target.") with { DistMin = 30, DistMax = 40, Yaw = 12, MinAngle = 3, Window = 0.8f },
        X("big", "Big Reflex", "Body-size targets pop anywhere in front: the reaction, not the precision.") with { Radius = 0.4f, Yaw = 35, MinAngle = 8, Window = 0.7f },
        X("tiny", "Tiny Reflex", "Half-size heads pop close by: react and land precisely.") with { Radius = 0.07f, Yaw = 10, MinAngle = 3, Window = 0.9f },
        X("rapid", "Rapid Reflex", "Short pauses (0.3–0.8 s) between pop-ups: stay ready.") with { DelayMin = 0.3f, DelayMax = 0.8f, Yaw = 15, MinAngle = 4, Window = 0.6f },
        X("patient", "Patient Reflex", "Long, random pauses (1.5–4 s): don't anticipate.") with { DelayMin = 1.5f, DelayMax = 4f, Yaw = 15, MinAngle = 4, Window = 0.6f },
        X("vertical", "Vertical Reflex", "Heads pop above and below: react on the vertical axis.") with { Yaw = 6, PitchMin = -6, PitchMax = 18, MinAngle = 5, Window = 0.8f },
        X("double", "Double Reflex", "Two heads pop together: hit both before they vanish.") with { Count = 2, Yaw = 18, MinAngle = 4, Window = 1.1f },
        X("close", "Close Reflex", "Big heads at 4–6 m, wide angles: a close-range surprise.") with { Radius = 0.2f, DistMin = 4, DistMax = 6, Yaw = 35, MinAngle = 10, Window = 0.7f },
        X("mixed", "Mixed Reflex", "Every pop-up has a new distance, size and window.") with { Radius = 0.14f, DistMin = 6, DistMax = 35, Yaw = 25, MinAngle = 3, Window = 0.75f },
        F("coach-brake-near", "Coach: controlled braking", "Single stationary targets. Land, correct once if needed, and click. Keep the same sensitivity for the whole block.")
            with { NameEs = "Coach: frenado controlado", DescriptionEs = "Blancos inmóviles de uno en uno. Aterriza, corrige una vez si hace falta y pulsa. Mantén la sensibilidad durante todo el bloque.",
                CategoryOverride = "Sensitivity", Count = 1, TapOnly = true, Yaw = 16, MinAngle = 5, DistMin = 14, DistMax = 14.5f, Radius = .14f },
        F("coach-brake-wide", "Coach: wide-angle braking", "Separate wide-angle control from micro precision. Stop on the target before clicking; compare speed and long/short errors.")
            with { NameEs = "Coach: frenado en ángulos amplios", DescriptionEs = "Separa el control de ángulos amplios de la micropuntería. Frena sobre el objetivo antes del clic; compara velocidad y errores largos y cortos.",
                CategoryOverride = "Sensitivity", Count = 1, TapOnly = true, Yaw = 55, MinAngle = 25, DistMin = 14, DistMax = 14.5f, Radius = .14f },
        M("coach-micro-confirm", "Coach: deliberate micro correction", "Tiny stationary offsets. Make one precise correction and confirm before firing. Prioritize clean first shots, then repeat faster.")
            with { NameEs = "Coach: microcorrección deliberada", DescriptionEs = "Desplazamientos pequeños e inmóviles. Haz una corrección precisa y confirma antes del disparo. Prioriza primeros tiros limpios y después repite más rápido.",
                CategoryOverride = "Sensitivity", TapOnly = true, OffMin = .45f, OffMax = 1.7f, Radius = .10f },
        F("settle-confirm", "Brake and confirm", "Hold fire and keep your aim steady on each target for 120 ms before switching.")
            with { Walls = 1, Count = 3, ContactSeconds = 0.12f, Radius = 0.14f, Yaw = 28f },
        F("moving-confirm", "Acquire and follow", "Acquire a moving target, follow it for 160 ms and switch after the kill.")
            with { Count = 3, ContactSeconds = 0.16f, Radius = 0.18f, Drift = 1.8f, VerticalDrift = 0.35f },
        F("stop-tap", "Stop and shoot", "Strafe with the Classic, release movement and confirm the shot on a stationary target.")
            with { SideStep = true, TapOnly = true, Walls = 1, Count = 2, Radius = 0.16f, DistMin = 12, DistMax = 18 },
        X("double-confirm", "Confirm two hits", "Hit once, read the new position and fire again within the same window.")
            with { HitsToClear = 2, TapOnly = true, Window = 1.2f, Radius = 0.18f, Yaw = 18f },
    };

    /// <summary>Everything playable through "flickx:" / "trackv:" / "microx:" / "reflex:": the core set first, then the
    /// scenario reproductions used by the routines.</summary>
    public static readonly AimVariant[] All = Base.Concat(ScenarioDrills.All).Concat(TrainingCatalog.All).Concat(TechniqueDrills.All).ToArray();

    public static AimVariant? Find(string keyBase, string id) =>
        All.FirstOrDefault(v => v.KeyBase.Equals(keyBase, StringComparison.OrdinalIgnoreCase) && v.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Factory for "flickx:close" style keys; an unknown id falls back to the family's first drill.</summary>
    public static TrainingMode Make(string keyBase, string id) =>
        (Find(keyBase, id) ?? CaValAim.Analysis.PersonalDrills.Resolve(id) ?? All.First(v => v.KeyBase.Equals(keyBase, StringComparison.OrdinalIgnoreCase))).Create();

    public static IEnumerable<Func<TrainingMode>> Factories() => All.Select(v => (Func<TrainingMode>)v.Create);
}

/// <summary>Placement helpers shared by the variant drills.</summary>
static class VariantMath
{
    /// <summary>Lowest pitch that keeps a target of radius <paramref name="r"/> above the floor at distance <paramref name="d"/>.</summary>
    public static float Floor(float eyeY, float d, float r) =>
        Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp((r + 0.2f - eyeY) / Mathf.Max(0.5f, d), -1f, 1f)));

    /// <summary>
    /// Demo queue for expiring heads: pick the next head a bullet can actually clear. A head whose centre line is
    /// blocked by another head can only be hit after its blocker, so a visible head that blocks an earlier deadline
    /// is prioritised; the budget is the per-acquisition time that keeps every remaining deadline feasible when the
    /// chosen head goes first and the rest follow earliest-deadline order (seconds).
    /// </summary>
    public static int PickExpiring(Vector3 eye, ReadOnlySpan<Vector3> pos, ReadOnlySpan<float> radius,
        ReadOnlySpan<float> rem, out float budget)
    {
        int n = pos.Length;
        Span<int> blocker = stackalloc int[n];
        for (int i = 0; i < n; i++) blocker[i] = Blocker(eye, pos, radius, i);
        // Deadline pressure of a visible head: its own deadline or that of any head it (transitively) blocks.
        Span<float> eff = stackalloc float[n];
        for (int i = 0; i < n; i++) eff[i] = rem[i];
        for (int pass = 0; pass < n; pass++)
            for (int j = 0; j < n; j++)
                if (blocker[j] >= 0 && eff[j] < eff[blocker[j]]) eff[blocker[j]] = eff[j];
        int chosen = -1; float bestPri = float.MaxValue, bestOwn = float.MaxValue;
        bool anyFront = false;
        for (int i = 0; i < n; i++)
        {
            if (blocker[i] >= 0) continue;
            anyFront = true;
            if (eff[i] < bestPri || (eff[i] == bestPri && rem[i] < bestOwn))
            { bestPri = eff[i]; bestOwn = rem[i]; chosen = i; }
        }
        if (!anyFront)
            for (int i = 0; i < n; i++) if (rem[i] < bestOwn) { bestOwn = rem[i]; chosen = i; }
        budget = chosen < 0 ? 0f : BudgetFor(rem, chosen);
        return chosen;
    }

    /// <summary>Per-acquisition time (seconds) that keeps every deadline feasible when head <paramref name="chosen"/>
    /// goes first and the rest follow earliest-deadline order.</summary>
    public static float BudgetFor(ReadOnlySpan<float> rem, int chosen)
    {
        int n = rem.Length;
        int k = 1;
        for (int i = 0; i < n; i++) if (i != chosen && rem[i] < rem[chosen]) k++;
        Span<float> d = stackalloc float[n];
        for (int i = 0; i < n; i++) d[i] = rem[i];
        for (int i = 1; i < n; i++)
        {
            float x = d[i]; int j = i - 1;
            while (j >= 0 && d[j] > x) { d[j + 1] = d[j]; j--; }
            d[j + 1] = x;
        }
        float budget = d[k - 1];
        for (int r = 1; r < k; r++) budget = MathF.Min(budget, d[r - 1] / (r + 1));
        for (int r = k + 1; r <= n; r++) budget = MathF.Min(budget, d[r - 1] / r);
        return budget;
    }

    /// <summary>The head hit first when firing at head <paramref name="i"/>'s centre, or -1 if that is head i.</summary>
    public static int Blocker(Vector3 eye, ReadOnlySpan<Vector3> pos, ReadOnlySpan<float> radius, int i)
    {
        Vector3 d = pos[i] - eye;
        float dist = d.Length();
        if (dist < 1e-4f) return -1;
        Vector3 u = d / dist;
        float first = dist - radius[i];
        int who = -1;
        for (int j = 0; j < pos.Length; j++)
        {
            if (j == i) continue;
            Vector3 oj = pos[j] - eye;
            float proj = oj.Dot(u);
            if (proj <= 0f) continue;
            float r = radius[j];
            float perp2 = oj.LengthSquared() - proj * proj;
            if (perp2 >= r * r) continue;
            float entry = proj - MathF.Sqrt(r * r - perp2);
            if (entry < first) { first = entry; who = j; }
        }
        return who;
    }
}

/// <summary>Flicking drill from an <see cref="AimVariant"/>: 1–5 static (or drifting) targets, hit to respawn.</summary>
public sealed class FlickVariantMode : TrainingMode
{
    AimVariant v;
    public FlickVariantMode(AimVariant v) => this.v = v;

    public override string Key => v.Key;
    public override string Name => v.DisplayName;
    public override string Description => v.DisplayDescription;
    public override string Category => v.Category;
    public override int? PreferredTier => v.Id.StartsWith("sc-", StringComparison.Ordinal) ? 2 : null;
    public override string SimKind => v.ContactSeconds > 0 ? "track"
        : v.Drift != 0 || v.VerticalDrift != 0 || v.DriftWidth > 0 ? "bot" : "static"; // moving heads need pursuit, not a locked point
    public override bool UsesHeadshots => false;
    public override bool SupportsAdaptive => v.SupportsAdaptiveClicking;
    public override bool Movement => v.SideStep;
    public override bool HoldFire => v.ContactSeconds > 0;
    public override bool TargetAlive(int id)
    {
        for (int i = 0; i < ids.Length; i++) if (ids[i] == id) return true;
        return false;
    }
    public bool RegeneratingTargets => v.RegenSeconds > 0;
    public override bool FocusShotHits(int id, Vector3 origin, Vector3 direction)
    {
        int best = TargetAlong(origin, direction, G.BulletWallDist, out _);
        return best >= 0 && ids[best] == id;
    }
    public override bool WeaponSlots => !v.SideStep && Weapon != WeaponKind.None;
    public override bool SingleClick => v.TapOnly && v.ContactSeconds <= 0;
    public override WeaponKind Weapon => v.SideStep ? WeaponKind.Classic
        : v.ContactSeconds > 0 || v.TapOnly ? WeaponKind.None : base.Weapon;
    public override string? Prompt => v.ContactSeconds > 0
        ? (Loc.Spanish ? "Mantén pulsado disparo y conserva la mira en el blanco hasta eliminarlo." : "Hold fire and stay on each target until it clears.")
        : null;
    public override float Accuracy => v.ContactSeconds > 0 ? (held > 0 ? onTarget / held : 0) : base.Accuracy;

    Target[] t = Array.Empty<Target>();
    int[] ids = Array.Empty<int>();
    float[] drift = Array.Empty<float>();
    Vector3[] home = Array.Empty<Vector3>();
    int contactIndex = -1;
    float contact, held, onTarget;
    ContactHealth[] health = Array.Empty<ContactHealth>();
    int nextId = 1, expired;
    bool atCentre;
    int demoPickSlot = -1, demoPickId;

    public override AimFocus? Focus
    {
        get
        {
            // A drill whose heads expire asks for a queue, not a chase: the head closest to dying among the
            // heads a bullet can actually reach comes first, so no head is left behind (or wasted behind another
            // head's hitbox) while the crosshair hops between the nearest ones. The drill preview shows that (it
            // is the technique the task asks for); a live player is scored on what is under the crosshair, so its
            // focus stays the nearest head.
            if (G.Demo && v.Life > 0 && t.Length > 0)
            {
                Span<Vector3> pos = stackalloc Vector3[t.Length];
                Span<float> rad = stackalloc float[t.Length];
                Span<float> rem = stackalloc float[t.Length];
                for (int i = 0; i < t.Length; i++)
                {
                    pos[i] = t[i].GlobalPosition; rad[i] = t[i].Radius;
                    rem[i] = MathF.Max(0f, v.Life - (Now - t[i].SpawnTime));
                }
                // Deadline order never changes while heads live, so once committed to a visible head keep it
                // until it dies: only a head drifting in front of it can force a switch (to its blocker).
                int pick;
                if (demoPickSlot >= 0 && demoPickId == ids[demoPickSlot]
                    && VariantMath.Blocker(G.View.Eye, pos, rad, demoPickSlot) < 0)
                    pick = demoPickSlot;
                else
                {
                    pick = VariantMath.PickExpiring(G.View.Eye, pos, rad, rem, out _);
                    if (pick >= 0) { demoPickSlot = pick; demoPickId = ids[pick]; }
                }
                if (pick >= 0)
                {
                    float budget = MathF.Max(0.02f, VariantMath.BudgetFor(rem, pick) - v.ContactSeconds);
                    return new AimFocus(ids[pick], pos[pick], rad[pick], budget);
                }
            }
            int best = -1; float bestA = float.MaxValue;
            for (int i = 0; i < t.Length; i++)
            {
                float a = AngleFromCrosshair(t[i].GlobalPosition);
                if (a < bestA) { bestA = a; best = i; }
            }
            return best < 0 ? null : new AimFocus(ids[best], t[best].GlobalPosition, t[best].Radius);
        }
    }

    protected override void Setup()
    {
        v = v.At(Tier); // the tier chosen in the menu / pause menu scales the authored drill
        int n = Math.Clamp(v.Count, 1, 18);
        t = new Target[n]; ids = new int[n]; drift = new float[n];
        home = new Vector3[n];
        health = Enumerable.Range(0, n).Select(_ => new ContactHealth()).ToArray();
        demoPickSlot = -1; demoPickId = 0;
        for (int i = 0; i < n; i++) { t[i] = G.SpawnTarget(v.Radius); Spawn(i, first: true); }
    }

    void Spawn(int i, bool first = false)
    {
        if (Adapt is { } a) t[i].SetRadius(v.RadiusAt(a.Level, Tier));
        float radius = t[i].Radius;
        float d = R(v.DistMin, v.DistMax);
        float lo = Mathf.Max(v.PitchMin, VariantMath.Floor(G.View.Eye.Y, d, radius));
        float hi = Mathf.Max(lo + 0.5f, v.PitchMax);
        float yaw = 0, pitch = 1f;
        if (v.Pattern == AimPattern.CenterOut && !atCentre && !first)
        {
            atCentre = true; // back to the centre
        }
        else
        {
            atCentre = false;
            for (int k = 0; k < 40; k++)
            {
                float centre = v.Walls > 0 ? (i % v.Walls) * (360f / v.Walls) : v.Pattern == AimPattern.Wide ? G.View.ViewYaw : 0;
                yaw = centre + R(-v.Yaw, v.Yaw);
                pitch = v.Pattern switch
                {
                    AimPattern.Horizontal => 0f, // strictly head height: every target sits on the same horizontal line
                    _ => R(lo, hi),
                };
                if (v.Pattern == AimPattern.Vertical) yaw = R(-Mathf.Min(8f, v.Yaw), Mathf.Min(8f, v.Yaw));
                var p = PositionFor(yaw, pitch, d, centre);
                bool farEnough = first || AngleFromCrosshair(p) >= v.MinAngle;
                bool apart = true;
                for (int j = 0; j < t.Length; j++) if (j != i && t[j] != null && t[j].Position.DistanceTo(p) < v.Radius * 4f) apart = false;
                // A head behind a wall can neither be seen nor shot. The wall panels are visual only, so they never
                // block the shot; the free-standing heads must stay in the open.
                bool visible = v.Walls > 0 || G.LineOfSight(G.View.Eye, p);
                if (farEnough && apart && visible) break;
            }
            if (v.Walls == 0 && !G.LineOfSight(G.View.Eye, PositionFor(yaw, pitch, d, 0)))
            {
                // Every candidate was blocked (the view drifted until the cone sat behind a wall): put the head in
                // the drill's own cone, in front of the range, where it can be seen and hit.
                for (int k = 0; k < 40; k++)
                {
                    yaw = R(-v.Yaw, v.Yaw);
                    pitch = v.Pattern == AimPattern.Horizontal ? 0f : R(lo, hi);
                    var p = PositionFor(yaw, pitch, d, 0);
                    bool farEnough = first || AngleFromCrosshair(p) >= v.MinAngle;
                    bool apart = true;
                    for (int j = 0; j < t.Length; j++) if (j != i && t[j] != null && t[j].Position.DistanceTo(p) < v.Radius * 4f) apart = false;
                    if (farEnough && apart && G.LineOfSight(G.View.Eye, p)) break;
                }
            }
        }
        float wallYaw = v.Walls > 0 ? (i % v.Walls) * (360f / v.Walls) : 0;
        home[i] = t[i].Position = atCentre ? G.View.Eye + PlayerView.Dir(0f, 1f) * d : PositionFor(yaw, pitch, d, wallYaw);
        t[i].SpawnTime = Now;
        drift[i] = v.Drift > 0 ? (Rng.Next(2) == 0 ? -1 : 1) * v.Drift : 0f;
        ids[i] = nextId++;
        health[i].Reset();
        if (!first) Event("target_spawn", ids[i], AngleFromCrosshair(t[i].Position));
    }

    Vector3 PositionFor(float yaw, float pitch, float distance, float wallYaw)
    {
        var dir = PlayerView.Dir(yaw, pitch);
        if (v.Walls == 0) return G.View.Eye + dir * distance;
        float depth = (v.DistMin + v.DistMax) * 0.5f;
        if (v.Walls > 1) depth = Math.Min(depth, 9f); // all panels must fit inside the range, including the rear wall
        float along = dir.Dot(PlayerView.Dir(wallYaw, 0));
        var point = G.View.Eye + dir * (depth / Math.Max(0.2f, along));
        point.Y = Math.Max(v.Radius + 0.03f, point.Y);
        return point;
    }

    public override void Update(float dt)
    {
        for (int i = 0; i < t.Length; i++)
        {
            if (v.VerticalDrift != 0 || v.DriftWidth > 0)
            {
                float age = Now - t[i].SpawnTime;
                float horizontal = v.DriftWidth > 0
                    ? v.DriftWidth * Mathf.Sin(age * drift[i] / v.DriftWidth)
                    : drift[i] * 0.42f * Mathf.Sin(age * 2.4f);
                var p = home[i] + new Vector3(horizontal,
                    (v.Pattern == AimPattern.Horizontal ? 0f : v.VerticalDrift) * (Mathf.Sin(age * 3.1f + i) - Mathf.Sin(i)), 0);
                p.Y = Math.Max(v.Radius + 0.03f, p.Y);
                t[i].Position = p;
            }
            else if (drift[i] != 0)
            {
                var p = t[i].Position;
                p.X += drift[i] * dt;
                float lim = Mathf.Max(2f, Mathf.Abs(p.Z) * Mathf.Tan(Mathf.DegToRad(Mathf.Min(70f, v.Yaw))));
                if (Mathf.Abs(p.X) > lim) { p.X = Mathf.Sign(p.X) * lim; drift[i] = -drift[i]; }
                if (G.Demo && v.Life > 0f && OverlapsHead(i, p))
                {
                    // Two expiring heads must not eclipse each other in the demonstration: once fully covered, the
                    // urgent head cannot be hit at all. Turn the mover before the hitboxes overlap (live drills keep
                    // their authored motion unchanged).
                    drift[i] = -drift[i];
                    p = t[i].Position;
                    p.X += drift[i] * dt;
                    if (Mathf.Abs(p.X) > lim) { p.X = Mathf.Sign(p.X) * lim; drift[i] = -drift[i]; }
                    if (OverlapsHead(i, p)) p = t[i].Position;
                }
                t[i].Position = p;
            }
            if (v.Life > 0 && Now - t[i].SpawnTime > v.Life)
            {
                expired++; Score -= 30; G.Sound("fail", 0.4f); Event("target_expired", ids[i]);
                Adapt?.Miss();
                Spawn(i);
            }
        }
        if (v.ContactSeconds > 0) TrackContact(dt);
    }

    /// <summary>Would this head's projected hitbox overlap another live head from the player's viewpoint?</summary>
    bool OverlapsHead(int slot, Vector3 candidate)
    {
        Vector3 a = candidate - G.View.Eye;
        float da = a.Length();
        if (da < 1e-4f) return true;
        float ra = MathF.Asin(Math.Clamp(t[slot].Radius / da, 0f, 0.999f));
        for (int j = 0; j < t.Length; j++)
        {
            if (j == slot) continue;
            Vector3 b = t[j].GlobalPosition - G.View.Eye;
            float db = b.Length();
            if (db < 1e-4f) continue;
            float rb = MathF.Asin(Math.Clamp(t[j].Radius / db, 0f, 0.999f));
            if (a.AngleTo(b) < ra + rb + Mathf.DegToRad(0.03f)) return true;
        }
        return false;
    }

    int TargetAlong(Vector3 o, Vector3 d, float limit, out float bestD)
    {
        int best = -1;
        bestD = limit;
        for (int i = 0; i < t.Length; i++)
        {
            float h = t[i].Ray(o, d);
            if (h < bestD) { bestD = h; best = i; }
        }
        return best;
    }

    void TrackContact(float dt)
    {
        int best = G.TriggerHeld ? TargetAlong(G.View.Eye, G.View.Forward, float.PositiveInfinity, out _) : -1;
        if (v.RegenSeconds > 0)
            for (int i = 0; i < health.Length; i++)
                health[i].Tick(i == best, dt, v.ContactSeconds, v.RegenDelay, v.RegenSeconds);
        if (G.TriggerHeld) held += dt;
        if (best != contactIndex) { contactIndex = best; contact = 0; }
        if (best < 0) return;
        onTarget += dt;
        contact = v.RegenSeconds > 0 ? health[best].Progress : contact + dt;
        if (contact + 1e-5f < v.ContactSeconds) return;
        ClearTarget(best);
        contact = 0;
    }

    public override float OnBullet(Vector3 o, Vector3 d, bool accurate)
    {
        Shots++;
        int best = TargetAlong(o, d, G.BulletWallDist, out float bestD);
        if (best < 0)
        {
            Score -= 20;
            if (Adapt is { } a) { a.Miss(); t[0].SetRadius(v.RadiusAt(a.Level, Tier)); }
            return float.PositiveInfinity;
        }
        Hits++;
        LastShotZone = HitZone.Head;
        Adapt?.Hit();
        ClearTarget(best);
        return bestD;
    }

    void ClearTarget(int best)
    {
        float ms = (Now - t[best].SpawnTime) * 1000f;
        Kills++;
        KillTimes.Add(ms);
        Event("target_hit", ids[best], ms);
        Score += v.ContactSeconds > 0 ? 100 : 100 + (int)Mathf.Max(0, (900 - ms) / 6);
        G.Sound(v.Radius <= 0.16f ? "head" : "body", 0.8f);
        t[best].Hit();
        Spawn(best);
    }

    public override IEnumerable<(string Label, string Value)> ResultLines()
    {
        bool es = Loc.Spanish;
        if (v.ContactSeconds > 0)
        {
            yield return (es ? "Tiempo en blanco al disparar" : "Time on target while firing", $"{Accuracy:P1}");
            yield return (es ? "Blancos eliminados" : "Targets cleared", Kills.ToString());
            yield break;
        }
        yield return (es ? "Precisión" : "Accuracy", $"{Accuracy * 100:0.0}%  ({Hits}/{Shots})");
        yield return (es ? "Tiempo medio de impacto" : "Median time to hit", KillTimes.Count > 0 ? $"{Median(KillTimes):0} ms" : "—");
        if (v.Life > 0) yield return (es ? "Objetivos caducados" : "Expired targets", expired.ToString());
    }
}

/// <summary>Micro-adjustment drill from an <see cref="AimVariant"/>: each new head a small step from the last.</summary>
public sealed class MicroVariantMode : TrainingMode
{
    AimVariant v;
    public MicroVariantMode(AimVariant v) => this.v = v;

    public override string Key => v.Key;
    public override string Name => v.DisplayName;
    public override string Description => v.DisplayDescription;
    public override string Category => v.Category;
    public override int? PreferredTier => v.Id.StartsWith("sc-", StringComparison.Ordinal) ? 2 : null;
    public override string SimKind => v.Drift != 0 || v.VerticalDrift != 0 ? "bot" : "static"; // drifting heads need pursuit
    public override bool SingleClick => v.TapOnly;
    public override bool SupportsAdaptive => v.SupportsAdaptiveClicking;
    public override WeaponKind Weapon => v.TapOnly ? WeaponKind.None : base.Weapon;
    public override bool TargetAlive(int id)
    {
        for (int i = 0; i < ids.Length; i++) if (ids[i] == id) return true;
        return false;
    }
    public override bool FocusShotHits(int id, Vector3 origin, Vector3 direction)
    {
        int best = -1; float bestD = float.PositiveInfinity;
        for (int i = 0; i < t.Length; i++)
        {
            float h = t[i].Ray(origin, direction);
            if (h < bestD && h < G.BulletWallDist) { bestD = h; best = i; }
        }
        return best >= 0 && ids[best] == id;
    }

    Target[] t = Array.Empty<Target>();
    int[] ids = Array.Empty<int>();
    float[] drift = Array.Empty<float>();
    float[] vertical = Array.Empty<float>();
    Vector3[] home = Array.Empty<Vector3>();
    float yaw, pitch = 2f, lastMs = -1;
    int nextId = 1, expired;
    int demoPickSlot = -1, demoPickId;
    const float PatchYaw = 14f, PatchLo = -2f, PatchHi = 9f;

    public override AimFocus? Focus
    {
        get
        {
            // Same queue rule as the flick drills: in a demo of a drill whose heads expire, the head closest to
            // dying among the heads the bullet can reach first is the next one to clear, with the per-acquisition
            // time budget that keeps every remaining deadline feasible. A head hidden behind another head waits
            // until its blocker has been shot, and the committed head is kept until it dies.
            if (G.Demo && v.Life > 0 && t.Length > 0)
            {
                Span<Vector3> pos = stackalloc Vector3[t.Length];
                Span<float> rad = stackalloc float[t.Length];
                Span<float> rem = stackalloc float[t.Length];
                for (int i = 0; i < t.Length; i++)
                {
                    pos[i] = t[i].GlobalPosition; rad[i] = t[i].Radius;
                    rem[i] = MathF.Max(0f, v.Life - (Now - t[i].SpawnTime));
                }
                int pick;
                if (demoPickSlot >= 0 && demoPickId == ids[demoPickSlot]
                    && VariantMath.Blocker(G.View.Eye, pos, rad, demoPickSlot) < 0)
                    pick = demoPickSlot;
                else
                {
                    pick = VariantMath.PickExpiring(G.View.Eye, pos, rad, rem, out _);
                    if (pick >= 0) { demoPickSlot = pick; demoPickId = ids[pick]; }
                }
                if (pick >= 0)
                {
                    float budget = MathF.Max(0.02f, VariantMath.BudgetFor(rem, pick));
                    return new AimFocus(ids[pick], pos[pick], rad[pick], budget);
                }
            }
            int best = -1; float bestA = float.MaxValue;
            for (int i = 0; i < t.Length; i++)
            {
                float a = AngleFromCrosshair(t[i].GlobalPosition);
                if (a < bestA) { bestA = a; best = i; }
            }
            return best < 0 ? null : new AimFocus(ids[best], t[best].GlobalPosition, t[best].Radius);
        }
    }

    protected override void Setup()
    {
        v = v.At(Tier);
        int n = Math.Clamp(v.Count, 1, 3);
        t = new Target[n]; ids = new int[n]; drift = new float[n]; vertical = new float[n]; home = new Vector3[n];
        demoPickSlot = -1; demoPickId = 0;
        for (int i = 0; i < n; i++) { t[i] = G.SpawnTarget(v.Radius); Place(i, i == 0 ? 0f : 2f, 2f, first: true); }
    }

    void Place(int i, float y, float p, bool first = false)
    {
        if (Adapt is { } a) t[i].SetRadius(v.RadiusAt(a.Level, Tier));
        float d = R(v.DistMin, v.DistMax);
        p = Mathf.Max(p, VariantMath.Floor(G.View.Eye.Y, d, t[i].Radius));
        if (i == 0) { yaw = y; pitch = p; }
        t[i].Position = home[i] = G.View.Eye + PlayerView.Dir(y, p) * d;
        t[i].SpawnTime = Now;
        drift[i] = v.Drift > 0 ? (Rng.Next(2) == 0 ? -1 : 1) * v.Drift : 0f;
        vertical[i] = v.VerticalDrift;
        ids[i] = nextId++;
        if (!first) Event("target_spawn", ids[i], AngleFromCrosshair(t[i].Position));
    }

    /// <summary>Angular gap from a candidate head to its nearest live neighbour, after accounting for both hitboxes.</summary>
    float PlacementClearance(int slot, Vector3 candidate)
    {
        float nearest = float.MaxValue;
        Vector3 eye = G.View.Eye;
        Vector3 direction = (candidate - eye).Normalized();
        float candidateDistance = eye.DistanceTo(candidate);
        float candidateRadius = MathF.Atan2(t[slot].Radius, candidateDistance);
        for (int j = 0; j < t.Length; j++)
        {
            if (j == slot || ids[j] == 0 || Now - t[j].SpawnTime >= v.Life) continue;
            Vector3 other = t[j].GlobalPosition;
            float otherDistance = eye.DistanceTo(other);
            float otherRadius = MathF.Atan2(t[j].Radius, otherDistance);
            float gap = direction.AngleTo((other - eye).Normalized()) - candidateRadius - otherRadius
                - Mathf.DegToRad(0.12f);
            nearest = MathF.Min(nearest, gap);
        }
        return nearest == float.MaxValue ? float.MaxValue : nearest;
    }

    /// <summary>The next head: a step of OffMin–OffMax degrees from the last, in the pattern's direction, kept inside a
    /// small patch in front of the player.</summary>
    void Next(int i)
    {
        float off = R(v.OffMin, v.OffMax);
        if (v.Pattern == AimPattern.Horizontal)
        {
            // A head-line drill never leaves the line: steps are yaw-only, and the edge of the patch flips the
            // direction instead of the generic "back toward the centre" step below (which would change the pitch).
            float side = Rng.Next(2) == 0 ? -1f : 1f;
            float nx = yaw + side * off;
            if (MathF.Abs(nx) > PatchYaw) nx = yaw - side * off;
            if (MathF.Abs(nx) > PatchYaw) nx = Mathf.Clamp(nx, -PatchYaw, PatchYaw);
            if (i == 0) Place(0, nx, pitch);
            else
            {
                float o2 = R(v.OffMin, v.OffMax), cx = yaw + (Rng.Next(2) == 0 ? -o2 : o2);
                Place(i, Mathf.Clamp(cx, -PatchYaw, PatchYaw), pitch);
            }
            return;
        }
        float ny = yaw, np = pitch;
        for (int k = 0; k < 24; k++)
        {
            float th = v.Pattern switch
            {
                AimPattern.Horizontal => Rng.Next(2) == 0 ? 0f : Mathf.Pi,
                AimPattern.Ladder => v.PitchMin >= 0 ? Mathf.Pi / 2 : (Rng.Next(2) == 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2),
                _ => R(0, Mathf.Tau),
            };
            ny = yaw + Mathf.Cos(th) * off;
            np = pitch + Mathf.Sin(th) * off;
            float lim = v.Pattern == AimPattern.Cluster ? 4f : PatchYaw;
            float hi = v.Pattern == AimPattern.Cluster ? 5f : PatchHi;
            if (Mathf.Abs(ny) <= lim && np >= PatchLo && np <= hi) break;
            if (k == 23)
            {
                // edge of the patch: step back toward its centre
                var c = new Vector2(-yaw, 2f - pitch);
                var dir = c.Length() > 1e-3f ? c.Normalized() : Vector2.Right;
                ny = yaw + dir.X * off; np = pitch + dir.Y * off;
            }
        }
        if (v.Pattern == AimPattern.Ladder && v.PitchMin >= 0 && np > PatchHi) np = PatchLo + 1f; // body-to-head: start low again
        if (i == 0) Place(0, ny, np);
        else
        {
            // the second head of a pair: a small step from the first one
            float th = R(0, Mathf.Tau), o2 = R(v.OffMin, v.OffMax);
            Place(i, yaw + Mathf.Cos(th) * o2, pitch + Mathf.Sin(th) * o2);
        }
    }

    Vector3 DriftOffset(int i, float age) => new(drift[i] * 0.6f * Mathf.Sin(age * 2.6f),
        (v.Pattern == AimPattern.Horizontal ? 0f : vertical[i]) * (Mathf.Sin(age * 3.1f + i) - Mathf.Sin(i)), 0);

    public override void Update(float dt)
    {
        for (int i = 0; i < t.Length; i++)
        {
            if (drift[i] != 0 || vertical[i] != 0)
            {
                float age = Now - t[i].SpawnTime;
                var p = home[i] + DriftOffset(i, age);
                p.Y = Math.Max(v.Radius + 0.03f, p.Y);
                if (G.Demo && v.Life > 0f && PlacementClearance(i, p) < 0f)
                {
                    // Reverse smoothly before one expiring head eclipses another: re-anchor the sinusoid at the
                    // current position so the preview shows a direction change, never a jump or a frozen target.
                    Vector3 current = t[i].Position;
                    drift[i] = -drift[i]; vertical[i] = -vertical[i];
                    home[i] = current - DriftOffset(i, age);
                    p = current;
                }
                t[i].Position = p;
            }
            if (v.Life > 0 && Now - t[i].SpawnTime > v.Life)
            {
                expired++; Score -= 30; G.Sound("fail", 0.4f); Event("target_expired", ids[i]);
                Adapt?.Miss();
                Next(i);
            }
        }
    }

    public override float OnBullet(Vector3 o, Vector3 d, bool accurate)
    {
        Shots++;
        int best = -1; float bestD = float.PositiveInfinity;
        for (int i = 0; i < t.Length; i++)
        {
            float h = t[i].Ray(o, d);
            if (h < bestD && h < G.BulletWallDist) { bestD = h; best = i; }
        }
        if (best < 0)
        {
            Score -= 20;
            if (Adapt is { } a) { a.Miss(); t[0].SetRadius(v.RadiusAt(a.Level, Tier)); }
            return float.PositiveInfinity;
        }
        float ms = (Now - t[best].SpawnTime) * 1000f;
        Hits++; Kills++;
        LastShotZone = HitZone.Head;
        KillTimes.Add(ms);
        lastMs = ms;
        Event("target_hit", ids[best], ms);
        Score += 100 + (int)Mathf.Max(0, (700 - ms) / 4);
        G.Sound("head", 0.7f);
        t[best].Hit();
        Adapt?.Hit();
        Next(best);
        return bestD;
    }

    public override IEnumerable<string> HudLines()
    {
        if (lastMs >= 0) yield return Loc.Spanish ? $"Última cabeza {lastMs:0} ms" : $"Last head {lastMs:0} ms";
    }

    public override IEnumerable<(string Label, string Value)> ResultLines()
    {
        bool es = Loc.Spanish;
        yield return (es ? "Precisión" : "Accuracy", $"{Accuracy * 100:0.0}%  ({Hits}/{Shots})");
        yield return (es ? "Tiempo medio de impacto" : "Median time to hit", KillTimes.Count > 0 ? $"{Median(KillTimes):0} ms" : "—");
        if (v.Life > 0) yield return (es ? "Cabezas caducadas" : "Expired heads", expired.ToString());
    }
}

/// <summary>Reflex drill from an <see cref="AimVariant"/>: heads pop up after a random pause for a short window.</summary>
public sealed class ReflexVariantMode : TrainingMode
{
    AimVariant v;
    public ReflexVariantMode(AimVariant v) => this.v = v;

    public override string Key => v.Key;
    public override string Name => v.DisplayName;
    public override string Description => v.DisplayDescription;
    public override string Category => v.Category;
    public override int? PreferredTier => v.Id.StartsWith("sc-", StringComparison.Ordinal) ? 2 : null;
    public override string SimKind => "static";
    public override bool SingleClick => v.TapOnly;
    public override WeaponKind Weapon => v.TapOnly ? WeaponKind.None : base.Weapon;
    public override bool TargetAlive(int id)
    {
        for (int i = 0; i < ids.Length; i++) if (ids[i] == id) return true;
        return false;
    }

    Target[] heads = Array.Empty<Target>();
    bool[] up = Array.Empty<bool>();
    int[] ids = Array.Empty<int>();
    int[] landed = Array.Empty<int>();
    float nextAt = 0.8f, window, lastMs = -1;
    int nextId = 1, shown, expired;

    public override AimFocus? Focus
    {
        get
        {
            int best = -1; float bestA = float.MaxValue;
            for (int i = 0; i < heads.Length; i++)
            {
                if (!up[i]) continue;
                float a = AngleFromCrosshair(heads[i].GlobalPosition);
                if (a < bestA) { bestA = a; best = i; }
            }
            return best < 0 ? null : new AimFocus(ids[best], heads[best].GlobalPosition, heads[best].Radius);
        }
    }

    protected override void Setup()
    {
        v = v.At(Tier);
        int n = Math.Clamp(v.Count, 1, 2);
        heads = new Target[n]; up = new bool[n]; ids = new int[n]; landed = new int[n];
        for (int i = 0; i < n; i++)
        {
            heads[i] = G.SpawnTarget(v.Radius);
            heads[i].Visible = false;
            heads[i].Position = new Vector3(0, -5, 0);
        }
    }

    void PopUp()
    {
        float maxA = 0;
        for (int i = 0; i < heads.Length; i++)
        {
            float d = R(v.DistMin, v.DistMax);
            float lo = Mathf.Max(v.PitchMin, VariantMath.Floor(G.View.Eye.Y, d, v.Radius));
            float hi = Mathf.Max(lo + 0.5f, v.PitchMax);
            Spot(i, d, lo, hi, out var pos, out float a);
            heads[i].Position = pos;
            heads[i].Visible = true;
            heads[i].SpawnTime = Now;
            up[i] = true;
            landed[i] = 0;
            ids[i] = nextId++;
            maxA = Mathf.Max(maxA, a);
            shown++;
            Event("target_spawn", ids[i], a);
        }
        window = v.Window + 0.008f * maxA;
    }

    /// <summary>
    /// Where a head pops up: in front of the player's current view (the drill follows where the player looks), but
    /// never behind a wall. The view drifts while the drill runs, and a head that pops up behind the range's back
    /// wall can neither be seen nor shot - a dead target, not a reflex test.
    /// </summary>
    bool Spot(int i, float d, float lo, float hi, out Vector3 pos, out float a)
    {
        for (int k = 0; k < 40; k++)
        {
            pos = G.View.Eye + PlayerView.Dir(G.View.ViewYaw + R(-v.Yaw, v.Yaw), R(lo, hi)) * d;
            a = AngleFromCrosshair(pos);
            bool apart = i == 0 || heads[0].Position.DistanceTo(pos) > v.Radius * 6f;
            if (a >= v.MinAngle && apart && G.LineOfSight(G.View.Eye, pos)) return true;
        }
        // The player is facing a wall: the head pops up in the drill's own cone, in front of the range.
        for (int k = 0; k < 40; k++)
        {
            pos = G.View.Eye + PlayerView.Dir(R(-v.Yaw, v.Yaw), R(lo, hi)) * d;
            a = AngleFromCrosshair(pos);
            bool apart = i == 0 || heads[0].Position.DistanceTo(pos) > v.Radius * 6f;
            if (a >= v.MinAngle && apart && G.LineOfSight(G.View.Eye, pos)) return true;
        }
        pos = G.View.Eye + PlayerView.Dir(0f, hi) * d;
        a = AngleFromCrosshair(pos);
        return false;
    }

    void Hide(int i)
    {
        up[i] = false;
        heads[i].Visible = false;
        heads[i].Position = new Vector3(0, -5, 0);
        if (!up.Any(u => u)) nextAt = Now + R(v.DelayMin, v.DelayMax);
    }

    public override void Update(float dt)
    {
        if (!up.Any(u => u))
        {
            if (Now >= nextAt) PopUp();
            return;
        }
        for (int i = 0; i < heads.Length; i++)
        {
            if (!up[i] || Now - heads[i].SpawnTime <= window) continue;
            expired++; Score -= 30; Event("target_expired", ids[i]);
            Hide(i);
        }
    }

    public override float OnBullet(Vector3 o, Vector3 d, bool accurate)
    {
        Shots++;
        int best = -1; float bestD = float.PositiveInfinity;
        for (int i = 0; i < heads.Length; i++)
        {
            if (!up[i]) continue;
            float h = heads[i].Ray(o, d);
            if (h < bestD && h < G.BulletWallDist) { bestD = h; best = i; }
        }
        if (best < 0) { Score -= 20; return float.PositiveInfinity; }
        float ms = (Now - heads[best].SpawnTime) * 1000f;
        Hits++;
        LastShotZone = HitZone.Head;
        if (++landed[best] < v.HitsToClear)
        {
            G.Sound("body", 0.55f);
            var target = heads[best];
            float shift = target.Position.DistanceTo(G.View.Eye) * Mathf.Tan(Mathf.DegToRad(R(3, 6)));
            target.Position += PlayerView.Dir(G.View.ViewYaw + (Rng.Next(2) == 0 ? -90 : 90), 0) * shift;
            ids[best] = nextId++;
            Event("target_spawn", ids[best], AngleFromCrosshair(target.Position));
            heads[best].Hit();
            return bestD;
        }
        Kills++;
        KillTimes.Add(ms);
        lastMs = ms;
        Event("target_hit", ids[best], ms);
        Score += 100 + (int)Mathf.Max(0, (800 - ms) / 4);
        G.Sound("head", 0.8f);
        heads[best].Hit();
        Hide(best);
        return bestD;
    }

    public override float Accuracy => Shots == 0 ? 0 : (float)Hits / Shots;

    public override IEnumerable<string> HudLines()
    {
        if (lastMs >= 0) yield return Loc.Spanish ? $"Último {lastMs:0} ms" : $"Last {lastMs:0} ms";
    }

    public override IEnumerable<(string Label, string Value)> ResultLines()
    {
        bool es = Loc.Spanish;
        yield return (es ? "Aciertos" : "Hit", es ? $"{Hits} de {shown} cabezas" : $"{Hits} of {shown} pop-ups");
        yield return (es ? "Tiempo medio de impacto" : "Median time to hit", KillTimes.Count > 0 ? $"{Median(KillTimes):0} ms" : "—");
        yield return (es ? "Precisión" : "Accuracy", $"{Accuracy * 100:0.0}%  ({Hits}/{Shots})");
        yield return (es ? "Cabezas perdidas" : "Missed pop-ups", expired.ToString());
    }
}

/// <summary>Tracking drill from an <see cref="AimVariant"/>: hold Mouse 1 on a target that moves in its own pattern.</summary>
public sealed class TrackVariantMode : TrackingDrill
{
    AimVariant v;
    public TrackVariantMode(AimVariant v) => this.v = v;

    public override string Key => v.Key;
    public override string Name => v.DisplayName;
    public override string Description => v.DisplayDescription;
    public override string Category => v.Category;
    public override int? PreferredTier => v.Id.StartsWith("sc-", StringComparison.Ordinal) ? 2 : null;

    float vx, vy, targetVx, targetVy, nextTurn, phase, dir = 1f, z, vz, speedNow;
    const float Ground = PlayerView.EyeHeight - 0.2f;
    float BaseY => PlayerView.EyeHeight;

    protected override void Setup()
    {
        v = v.At(Tier);
        target = G.SpawnTarget(v.Radius);
        z = -(v.DistMin + v.DistMax) / 2f;
        target.Position = new Vector3(0, BaseY, z);
        targetVx = v.Speed;
        speedNow = v.Speed;
        nextTurn = 0.6f;
    }

    public override void Update(float dt)
    {
        var p = target.Position;
        nextTurn -= dt;
        phase += dt;
        switch (v.Motion)
        {
            case TrackMotion.Strafe:
            case TrackMotion.Approach:
            case TrackMotion.Surge:
            {
                if (nextTurn <= 0)
                {
                    float s = v.Motion == TrackMotion.Surge ? R(v.Speed * 0.25f, v.Speed) : v.Speed;
                    targetVx = Rng.NextDouble() < v.StopChance ? 0 : (Rng.Next(2) == 0 ? -1 : 1) * s;
                    nextTurn = R(v.TurnMin, v.TurnMax);
                    DirectionChanged();
                }
                vx = Mathf.MoveToward(vx, targetVx, Difficulty.StrafeDecel * dt);
                p.X += vx * dt;
                if (v.Motion == TrackMotion.Approach)
                {
                    // walk toward you and back between DistMin and DistMax
                    if (vz == 0) vz = 2.5f;
                    z += vz * dt;
                    if (-z < v.DistMin) { z = -v.DistMin; vz = -vz; }
                    if (-z > v.DistMax) { z = -v.DistMax; vz = -vz; }
                    p.Z = z;
                }
                p.Y = BaseY;
                break;
            }
            case TrackMotion.Orbit:
            {
                if (nextTurn <= 0) { dir = -dir; nextTurn = R(1.5f, 3f); DirectionChanged(); }
                float w = v.Speed / Mathf.Max(0.5f, v.Width) * dir;
                phase += w * dt - dt; // phase in radians
                p.X = Mathf.Cos(phase) * v.Width;
                p.Y = BaseY + 0.6f + Mathf.Sin(phase) * v.Width * 0.45f;
                break;
            }
            case TrackMotion.Bob:
            {
                if (nextTurn <= 0) { targetVx = (Rng.Next(2) == 0 ? -1 : 1) * v.Speed; nextTurn = R(v.TurnMin, v.TurnMax); DirectionChanged(); }
                vx = Mathf.MoveToward(vx, targetVx, Difficulty.StrafeDecel * dt);
                p.X += vx * dt;
                p.Y = BaseY + 0.3f + Mathf.Sin(phase * 2.2f) * v.Height * 0.5f;
                break;
            }
            case TrackMotion.Figure8:
            {
                float w = v.Speed / Mathf.Max(0.5f, v.Width);
                p.X = Mathf.Sin(phase * w) * v.Width;
                p.Y = BaseY + 0.5f + Mathf.Sin(phase * w * 2f) * v.Height * 0.5f;
                if (nextTurn <= 0) { nextTurn = R(1f, 2f); DirectionChanged(); }
                break;
            }
            case TrackMotion.Zigzag:
            {
                if (nextTurn <= 0)
                {
                    targetVx = (Rng.Next(2) == 0 ? -1 : 1) * v.Speed;
                    targetVy = (Rng.Next(2) == 0 ? -1 : 1) * v.Speed * 0.45f;
                    nextTurn = R(v.TurnMin, v.TurnMax);
                    DirectionChanged();
                }
                vx = Mathf.MoveToward(vx, targetVx, Difficulty.StrafeDecel * dt);
                vy = Mathf.MoveToward(vy, targetVy, Difficulty.StrafeDecel * dt);
                p.X += vx * dt;
                p.Y += vy * dt;
                if (p.Y < BaseY - 0.6f || p.Y > BaseY + 2f) { p.Y = Mathf.Clamp(p.Y, BaseY - 0.6f, BaseY + 2f); targetVy = -targetVy; vy = 0; }
                break;
            }
            case TrackMotion.Jump:
            {
                bool grounded = p.Y <= Ground + 1e-3f && vy <= 0;
                if (nextTurn <= 0) { targetVx = (Rng.Next(2) == 0 ? -1 : 1) * v.Speed; nextTurn = R(v.TurnMin, v.TurnMax); DirectionChanged(); }
                if (grounded && Rng.NextDouble() < 1.6 * dt) { vy = MovementTuning.JumpSpeed; DirectionChanged(); }
                vx = Mathf.MoveToward(vx, targetVx, (grounded ? Difficulty.StrafeDecel : 6f) * dt);
                p.X += vx * dt;
                vy -= MovementTuning.Gravity * dt;
                p.Y += vy * dt;
                if (p.Y < Ground) { p.Y = Ground; vy = 0; }
                break;
            }
            case TrackMotion.Wander:
            {
                if (nextTurn <= 0)
                {
                    float th = R(0, Mathf.Tau);
                    targetVx = Mathf.Cos(th) * v.Speed;
                    targetVy = Mathf.Sin(th) * v.Speed * 0.5f;
                    nextTurn = R(0.6f, 1.5f);
                    DirectionChanged();
                }
                vx = Mathf.MoveToward(vx, targetVx, 8f * dt);
                vy = Mathf.MoveToward(vy, targetVy, 8f * dt);
                p.X += vx * dt;
                p.Y += vy * dt;
                if (p.Y < BaseY - 0.6f || p.Y > BaseY + 2f) { p.Y = Mathf.Clamp(p.Y, BaseY - 0.6f, BaseY + 2f); targetVy = -targetVy; vy = -vy; }
                break;
            }
        }
        if (Mathf.Abs(p.X) > v.Width && v.Motion is not (TrackMotion.Orbit or TrackMotion.Figure8))
        {
            p.X = Mathf.Sign(p.X) * v.Width;
            targetVx = -targetVx; vx = 0;
            DirectionChanged();
        }
        if (!p.IsFinite()) p = new Vector3(0, BaseY, z);
        target.Position = p;
        ScoreFrame(dt);
    }
}
