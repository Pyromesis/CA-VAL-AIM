using System.Globalization;
using Godot;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Modes;

namespace CaValAim.Analysis;

/// <summary>
/// DEV-ONLY simulated player (enabled with "--dev --simaim &lt;profile&gt;") used to validate the aim coach and the
/// sens finder end-to-end without a human. It only drives the mouse and the trigger.
/// <para>Human model (Meyer et al. optimized-submovement style):</para>
/// <list type="bullet">
/// <item>reaction delay ~ N(rt, rtSd) after a target appears (shorter for predictable targets: Gridshot, Spidershot's centre);</item>
/// <item>a minimum-jerk ballistic primary submovement whose amplitude has a gain error (gain ~ N(gain, gainSd)), direction
/// noise and Fitts-like duration MT = mtA + mtB·log2(1 + A/2r);</item>
/// <item>visually guided corrective submovements after a feedback latency, until the crosshair is within tol·r, then a
/// click after a confirmation delay (dwell);</item>
/// <item>moving targets: delayed proportional-derivative pursuit v = kv·v_target(t−d) + kp·e(t−d) with tremor / jitter;</item>
/// <item>sprays: learned pull-down feed-forward (gain "pull", start "pulldelay") plus the same delayed feedback.</item>
/// </list>
/// Profiles: pro (the drill previews: pro-level human pace, exact, no tremor), good, overshoot, undershoot, nomicro, premature, slow,
/// jitter, lowxhair, hesitate, curved, spraylate, runngun (movement can't be simulated: same as good).
/// Any parameter can be overridden: "good:pref=40,rt=0.3".
/// <para>pref = the cm/360 the sim is "used to": away from it the gain error follows the muscle-memory mismatch
/// (gain × (pref/cm)^0.5 → overshoot at higher sens, undershoot below), angular noise grows with sens, and movements
/// get slower / laggier at lower sens. Without pref the sim is at home at any sens.</para>
/// </summary>
public sealed class SimAim
{
    public readonly string Profile;
    readonly Random rng;
    readonly Prm p;
    readonly string mode;
    readonly bool sprayMode, transferMode, botMode, gridMode, sfMode;
    bool trackMode, staticTargets;   // mutable: the sens finder alternates static flick heads and a strafing target
    readonly WeaponDef? weapon;

    sealed class Prm
    {
        public float Rt = 0.235f, RtSd = 0.03f, RtPred = 0.13f;
        public float Gain = 0.99f, GainSd = 0.05f, Dir = 0.025f;     // ≈40% of off-target flicks overshoot (spec neutral)
        public float MtA = 0.05f, MtB = 0.042f;
        public float Lat = 0.09f, LatSd = 0.02f;
        public float CGain = 0.98f, CGainSd = 0.10f;
        public float Confirm = 0.06f, ConfirmSd = 0.02f, Tol = 0.8f;
        public float ConfirmMin = 0.02f, LandMin = 0.015f; // pro clicks the same frame: a moving head must not walk out of the shot
        public bool Pro;
        public float Tremor = 3f;                         // deg/s RMS (≈8 Hz)
        public float Delay = 0.12f, Kp = 5f, Kv = 1.0f, Jitter = 14f, Predict = 1.0f; // jitter ≈ human J 0.4–0.5
        public float Pull = 0.9f, PullDelay = 0.10f;
        public float IdlePitch = 0f;                      // where the crosshair rests between bot peeks (deg, 0 = head height)
        public bool NoMicro;                              // click right at the end of the primary
        public float Burst = 1.3f;                        // spray drills: seconds per spray (the drill preview sets the tier's length)
        public bool Hold;                                 // bot drills: hold the starting angle (no pre-aim at hidden enemies) and return to it (drill previews)
        public float Premature;                           // probability of clicking during the primary
        public float Bow, EndDrop;                        // curved flicks (fraction of A) / end below the head (deg)
        public float Pref;                                // preferred cm/360 (0 = none)
        public float Noise = 1f;                          // scales the hard-coded perception / correction / duration noise (pro = 0)
        public int Seed = 1234;
    }

    /// <param name="modeKey">The drill actually being played (warm-up routines change it per step); null = the --mode argument.</param>
    readonly int tier;
    readonly bool botDuel;

    public SimAim(string profile, string? modeKey = null, string? simKind = null, int tier = 1)
    {
        Profile = profile;
        this.tier = Math.Clamp(tier, 0, 4);
        p = new Prm();
        // "pro", "pro:hold=1" and "pro,hold=1" all name the same profile: the separator between the profile and its
        // overrides can be ":" (as documented) or "," (as the drill previews build it). Before, "pro,hold=1" fell
        // through to the default human profile and every preview played with tremor, jitter and a 60 ms confirm.
        int sep = profile.IndexOfAny(new[] { ':', ',' });
        string profileName = (sep >= 0 ? profile[..sep] : profile).Trim().ToLowerInvariant();
        string overrides = sep >= 0 ? profile[(sep + 1)..] : "";
        switch (profileName)
        {
            case "pro":
                // The drill previews: a flawless demonstration of pro-level technique, not a superhuman sample.
                // A real pro still reacts, travels with a human Fitts movement time and settles briefly before
                // clicking: fast enough to look sharp, slow enough to read the exercise. No error, tremor or
                // jitter, so every bullet lands where it was aimed.
                p.Rt = 0.21f; p.RtSd = 0.012f; p.RtPred = 0.14f;
                p.Gain = 1f; p.GainSd = 0f; p.Dir = 0f;
                p.MtA = 0.092f; p.MtB = 0.060f;
                p.Lat = 0.08f; p.LatSd = 0f;
                p.CGain = 1f; p.CGainSd = 0f;
                p.Confirm = 0.045f; p.ConfirmSd = 0f; p.ConfirmMin = p.LandMin = 0.02f; p.Tol = 0.7f; p.Pro = true;
                p.Tremor = 0f; p.Delay = 0f; p.Kp = 60f; p.Kv = 1.0f; p.Jitter = 0f;
                p.Pull = 1f; p.PullDelay = 0f; p.Noise = 0f;
                break;
            case "overshoot": p.Gain = 1.25f; p.GainSd = 0.07f; break;
            case "undershoot": p.Gain = 0.74f; p.GainSd = 0.06f; p.CGain = 0.72f; p.Lat = 0.11f; break;
            case "nomicro": p.NoMicro = true; p.GainSd = 0.09f; p.Dir = 0.04f; break;
            case "premature": p.Premature = 0.85f; break;
            case "slow": p.Rt = 0.43f; p.RtSd = 0.06f; p.RtPred = 0.30f; p.Lat = 0.16f; p.Confirm = 0.10f; p.MtB = 0.055f; p.Delay = 0.22f; p.Predict = 0.4f; break;
            case "jitter": p.Jitter = 48f; p.Kp = 9f; p.Tremor = 8f; break;
            case "lowxhair": p.IdlePitch = -3f; break;
            case "hesitate": p.Confirm = 0.32f; p.ConfirmSd = 0.05f; break;
            case "curved": p.Bow = 0.30f; p.EndDrop = 1.1f; break;
            case "spraylate": p.Pull = 0.1f; p.PullDelay = 0.6f; p.Kp = 1.2f; break;
            case "runngun":
                GD.PushWarning("SimAim: movement can't be simulated (the sim only drives the mouse); 'runngun' plays like 'good'.");
                break;
        }
        if (overrides.Length > 0)
            foreach (var kv in overrides.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var a = kv.Split('=', 2);
                if (a.Length != 2) continue;
                string k = a[0].Trim().ToLowerInvariant(), v = a[1].Trim();
                float f = float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;
                switch (k)
                {
                    case "pref": p.Pref = f; break;
                    case "rt": p.Rt = f; break;
                    case "rtsd": p.RtSd = f; break;
                    case "gain": p.Gain = f; break;
                    case "gainsd": p.GainSd = f; break;
                    case "dir": p.Dir = f; break;
                    case "mtb": p.MtB = f; break;
                    case "lat": p.Lat = f; break;
                    case "cgain": p.CGain = f; break;
                    case "confirm": p.Confirm = f; break;
                    case "tol": p.Tol = f; break;
                    case "tremor": p.Tremor = f; break;
                    case "delay": p.Delay = f; break;
                    case "kp": p.Kp = f; break;
                    case "kv": p.Kv = f; break;
                    case "jitter": p.Jitter = f; break;
                    case "predict": p.Predict = f; break;
                    case "pull": p.Pull = f; break;
                    case "pulldelay": p.PullDelay = f; break;
                    case "idlepitch": p.IdlePitch = f; break;
                    case "premature": p.Premature = f; break;
                    case "noise": p.Noise = f; break;
                    case "nomicro": p.NoMicro = f > 0; break;
                    case "hold": p.Hold = f > 0; break;
                    case "burst": p.Burst = f; break;
                    case "bow": p.Bow = f; break;
                    case "enddrop": p.EndDrop = f; break;
                    case "seed": p.Seed = (int)f; break;
                }
            }
        rng = new Random(p.Seed);
        var args = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).ToArray();
        int mi = Array.IndexOf(args, "--mode");
        mode = modeKey?.ToLowerInvariant() ?? (mi >= 0 && mi + 1 < args.Length ? args[mi + 1].ToLowerInvariant() : "");
        trackMode = mode is "tracking" or "airtrack" or "reacttrack";
        sprayMode = mode is "spray_vandal" or "spray_phantom";
        transferMode = mode == "spray_transfer";
        gridMode = mode == "gridshot";
        botMode = mode is "strafebots" or "peek" or "counterstrafe" or "peekduel" or "siteclear" or "flashmap" or "operator" or "deathmatch";
        staticTargets = mode is "flick" or "spider" or "gridshot" or "spray_vandal" or "spray_phantom" or "";
        weapon = mode == "spray_phantom" ? Weapons.Phantom : Weapons.Vandal;
        sfMode = mode == "sensfinder";
        if (sfMode || mode == "xhairfinder") staticTargets = true;
        switch (simKind)
        {
            case "static": staticTargets = true; botMode = trackMode = false; break;
            case "bot": botMode = true; staticTargets = trackMode = false; break;
            case "track": trackMode = true; staticTargets = botMode = false; break;
            case "spray": sprayMode = true; staticTargets = true; botMode = trackMode = false; break;
        }
        botDuel = botMode && !mode.StartsWith("flickx:", StringComparison.Ordinal)
            && !mode.StartsWith("microx:", StringComparison.Ordinal);
        if (p.Pro)
        {
            // The pace above is tuned for tier 1 (Regular). Drills whose targets expire or pop-ups whose window
            // shrinks at higher tiers have to be played faster there: scale the timing with the drill's own tier
            // multiplier so the demo stays just as clean and reads at the same relative speed.
            float[] tierMul = { 1.40f, 1.18f, 1.00f, 0.84f, 0.70f };
            float tm = tierMul[Math.Clamp(tier, 0, 4)] / tierMul[1];
            if (transferMode)
            {
                // One continuous spray: a bullet leaves every ~0.1 s, so the drag between agents must stay inside one
                // bullet interval and the tracking has no visual lag.
                p.Delay = 0f; p.Kp = 30f;
                p.Confirm = p.ConfirmMin = p.LandMin = 0f;
            }
            else if (mode.StartsWith("reflex:", StringComparison.Ordinal))
            {
                // Pop-up drills have short windows (0.3-1.0 s): an elite reaction and a compact flick, still readable.
                p.Rt = 0.14f; p.RtSd = 0.008f; p.RtPred = 0.12f;
                p.MtA = 0.045f; p.MtB = 0.032f;
                p.Confirm = 0.012f; p.ConfirmMin = p.LandMin = 0.01f; p.Lat = 0.05f;
                ScaleTiming(tm);
            }
            else if (mode == "popup")
            {
                p.ConfirmMin = p.LandMin = 0.012f;
                ScaleTiming(AimPlusTiers.PopupWindow(Math.Clamp(tier, 0, 4)) / AimPlusTiers.PopupWindow(1));
            }
            else if (mode is "flickx:timed" or "flickx:blitz" or "microx:timed" or "microx:quick")
                ScaleTiming(tm);
            else if (botDuel)
            {
                // Enemy bots react faster at higher ranks. The preview duels them at the same relative level instead
                // of keeping the Regular reaction and losing before its first shot; moving-head variants are not duels.
                ScaleTiming(tm * (tier >= 2 ? 0.8f : 1f));
                if (tier >= 3) p.Confirm = p.ConfirmMin = p.LandMin = 0f;
            }
        }
    }

    /// <summary>Shorten (or lengthen) the pro timing parameters for a drill/tier whose windows are tighter (or wider).</summary>
    void ScaleTiming(float s)
    {
        p.Rt = Math.Max(0.06f, p.Rt * s); p.RtSd *= s; p.RtPred = Math.Max(0.06f, p.RtPred * s);
        p.MtA = Math.Max(0.02f, p.MtA * s); p.MtB = Math.Max(0.015f, p.MtB * s);
        p.Confirm = Math.Max(0.008f, p.Confirm * s); p.ConfirmMin = Math.Max(0.006f, p.ConfirmMin * s); p.LandMin = Math.Max(0.006f, p.LandMin * s);
        p.Lat = Math.Max(0.03f, p.Lat * s);
    }

    // ---------------- state ----------------

    sealed class Move
    {
        public float T0, Mt, Dx, Dy, BowX, BowY, SPrev, BPrev, PremTau = -1;
        public bool Primary;
    }

    readonly record struct Seen(float T, float Ex, float Ey, float TYaw, float TPitch, int Id);
    readonly List<Seen> hist = new();

    bool locked, visible, prefired, primaryDone, pursuit;
    int lockId;
    Vector3 lockPoint;
    float trialStart, reactUntil = -1, evalAt = -1, clickAt = -1, missCheckAt = -1, lastClickAt = -9, lastShotAt = -9;
    float lockPace = 1f; // pro: deadline pressure scale for this lock (1 = normal human-pro pace)
    Move? cur;
    float tremX, tremY, jitX, jitY;
    float cntX, cntY;
    float burstUntil = -1, restUntil = -1, burstStart;
    bool firing;

    float Gauss(float mean, float sd)
    {
        double u1 = 1 - rng.NextDouble(), u2 = rng.NextDouble();
        return mean + sd * (float)(Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
    }

    static (float Yaw, float Pitch) Angles(Vector3 from, Vector3 to)
    {
        var d = (to - from).Normalized();
        return (Mathf.RadToDeg(Mathf.Atan2(d.X, -d.Z)), Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(d.Y, -1, 1))));
    }

    // The drill preview lives in a SubViewport, not directly under Main: find the session that owns this view,
    // otherwise bot drills think every hidden enemy is visible and the demo shoots through cover.
    GameSession? session;
    bool sessionSearched;

    GameSession? Session(PlayerView view)
    {
        if (sessionSearched) return session;
        sessionSearched = true;
        session = Find(Main.I, view);
        return session;

        static GameSession? Find(Node? n, PlayerView v)
        {
            if (n == null) return null;
            if (n is GameSession gs && ReferenceEquals(gs.View, v)) return gs;
            foreach (var c in n.GetChildren()) if (Find(c, v) is { } found) return found;
            return null;
        }
    }

    /// <summary>Long-range taps are only accurate once the recoil has recovered: never machine-gun the tiny heads.</summary>
    float ClickGap => mode == "longtaps" ? Math.Max(0.42f, (weapon?.RecoveryTime ?? 0.375f) + 0.05f) : 0.11f;
    // Deadline pressure: a preview clearing two almost-expired heads cannot always wait the normal tap interval.
    float ShotGap => lockPace < 1f ? Math.Min(ClickGap, 0.06f) : ClickGap;

    // sens-preference modulation (computed per frame; the sens finder changes the trial sens)
    float rho = 1, noiseMul = 1, slowMul = 1;

    void UpdatePref(float sens)
    {
        rho = 1; noiseMul = 1; slowMul = 1;
        if (p.Pref <= 0 || sens <= 0) return;
        int dpi = Main.I?.Settings.Dpi ?? 800;
        float cm = PlayerView.Cm360(sens, dpi);
        rho = p.Pref / cm;                 // > 1: faster than preferred (higher sens)
        float L = MathF.Log(rho);
        noiseMul = MathF.Exp(Math.Max(0, L));
        slowMul = MathF.Exp(Math.Max(0, -L) * 0.6f);
    }

    float GainMul => MathF.Pow(rho, 0.5f);

    // ---------------- main ----------------

    /// <summary>
    /// One frame of simulated input: mouse counts to apply (+x = turn right, +y = look down, like a real mouse)
    /// and the trigger state.
    /// </summary>
    public (Vector2 Counts, bool FireHeld, bool FirePressed) Next(float dt, float now, PlayerView view, AimFocus? focus, float sens,
        bool mayFire = true, float zoomMult = 1f)
    {
        UpdatePref(sens);
        home ??= view.ViewYaw;
        // EXACTLY the factor PlayerView.Look uses (the scoped / ADS multiplier belongs to the weapon): if the sim used
        // a different one, its corrections would be scaled wrong and every shot would land off the head.
        float k = PlayerView.DegPerCount * sens * (view.Zoom > 1f ? zoomMult / view.Zoom : 1f);
        float cy = view.ViewYaw, cp = view.ViewPitch;
        bool press = false;

        // ---- sens finder: a target that starts moving is the tracking segment ----
        if (sfMode && focus is { } sf)
        {
            bool moved = sf.Id == sfLastId && dt > 0 && sf.Point.DistanceTo(sfLastPoint) / dt > 0.3f;
            if (sf.Id != sfLastId) { trackMode = false; staticTargets = true; }
            else if (moved && !trackMode)
            {
                trackMode = true; staticTargets = false;
                if (locked) { primaryDone = true; pursuit = true; cur = null; evalAt = -1; clickAt = -1; missCheckAt = -1; }
            }
            sfLastId = sf.Id; sfLastPoint = sf.Point;
        }

        // ---- target lock ----
        if (focus is not { } f)
        {
            if (locked) Unlock();
        }
        // A player commits to the flick: while the primary submovement is still in flight another head can come
        // nearer to the crosshair, and re-aiming on every change cancels the movement before it lands - the demo
        // never finishes a flick and the heads expire one after the other. Keep the flick until it lands, then take
        // the new target.
        else if (!locked || (f.Id != lockId && cur == null && (!gridMode || now - lastClickAt < 0.15f)))
            Lock(f, now, view);

        float ex = 0, ey = 0, rDeg = 0.5f, tYaw = 0, tPitch = 0;
        if (locked && focus is { } fc)
        {
            // Keep the locked head's aim point current. Static drills normally report the same point every frame;
            // an expiring-head preview may instead report the visible sliver of that same head.
            var pt = fc.Id == lockId ? fc.Point : lockPoint;
            if (fc.Id == lockId) lockPoint = fc.Point;
            (tYaw, tPitch) = Angles(view.Eye, pt);
            ex = Mathf.Wrap(tYaw - cy, -180f, 180f);
            ey = tPitch - cp;
            rDeg = Mathf.RadToDeg(Mathf.Atan2(fc.Radius, Mathf.Max(0.1f, view.Eye.DistanceTo(pt))));
            hist.Add(new Seen(now, ex, ey, tYaw, tPitch, lockId));
            while (hist.Count > 0 && now - hist[0].T > 1.2f) hist.RemoveAt(0);

            // Bot drills: react to the enemy when it becomes visible (pre-aim the hidden position before that).
            if (botMode)
            {
                bool vis = Session(view)?.LineOfSight(view.Eye, pt) ?? true;
                if (vis && !visible)
                {
                    visible = true;
                    visibleAt = now;
                    cur = null; primaryDone = false; pursuit = false; evalAt = -1; clickAt = -1;
                    reactUntil = now + (p.Pro && mode == "peek" ? Math.Max(0.08f, p.RtPred * 0.7f)
                        : p.Pro && botDuel && tier >= 3 ? 0.02f
                        : p.Pro && botDuel && tier >= 2 ? Math.Max(0.06f, p.RtPred)
                        : Math.Max(0.12f, Gauss(p.Rt, p.RtSd)));
                }
                else if (!vis && visible)
                {
                    // Back behind cover: stop the trigger and hold the angle again. Without this the demo kept
                    // "seeing" a bot that had already gone back and fired through the pillar.
                    visible = false;
                    cur = null; primaryDone = false; pursuit = false; prefired = false;
                    evalAt = clickAt = missCheckAt = -1; firing = false;
                }
            }
        }

        float dx = 0, dy = 0;
        if (locked)
        {
            if (botMode && !visible)
            {
                // Pre-aim where the enemy is expected (head height + the profile's resting offset), no shooting.
                if (!prefired && now >= reactUntil)
                {
                    prefired = true;
                    float gx = p.Hold ? Mathf.Wrap((home ?? cy) - cy, -180f, 180f) : ex, gy = p.Hold ? p.IdlePitch - cp : ey + p.IdlePitch;
                    cur = new Move { T0 = now, Mt = (p.Hold ? 0.45f + MathF.Abs(gx) / 30f : 0.45f) * slowMul, Dx = p.Hold ? gx : gx * Gauss(0.9f, 0.05f), Dy = gy };
                }
            }
            else if (now >= reactUntil)
            {
                if (!primaryDone && cur == null) PlanPrimary(now, ex, ey, rDeg, view, dt);
                else if (primaryDone && (pursuit || trackMode || sprayMode || transferMode))
                {
                    // Continuous delayed pursuit for moving targets / sprays.
                    var (pex, pey, vx, vy) = Perceived(now - p.Delay * slowMul);
                    // A pure PD: the velocity feed-forward follows the target and the proportional term closes the
                    // remaining error. The aim point is where the target IS (the bullet lands in this very frame), so
                    // no extra lead is added here - a lead would overshoot and make the crosshair oscillate.
                    float kv = p.Kv * MathF.Pow(Math.Min(1f, rho), 0.25f), kp = p.Kp * MathF.Pow(Math.Min(1f, rho), 0.3f);
                    float ux = kv * vx + kp * pex, uy = kv * vy + kp * pey;
                    if ((sprayMode || transferMode) && firing && weapon != null)
                    {
                        // Feed-forward against the gun's ACTUAL heat (a rest between sprays only partly recovers it),
                        // both axes of the fixed pattern; the delayed feedback above cleans up the rest.
                        float heat = Session(view)?.Gun?.Heat ?? Math.Max(0f, (now - burstStart) * weapon.Rps);
                        float back = Math.Max(0f, heat - weapon.Rps * 0.03f);
                        float pitchRate = (WeaponDef.Lerp(weapon.Pitch, heat) - WeaponDef.Lerp(weapon.Pitch, back)) / 0.03f;
                        float yawRate = (WeaponDef.Lerp(weapon.Yaw, heat) - WeaponDef.Lerp(weapon.Yaw, back)) / 0.03f;
                        uy -= p.Pull * pitchRate;
                        ux -= p.Pull * yawRate;
                    }
                    dx += ux * dt; dy += uy * dt;
                    // A pro tracking controller settles on the head without crossing it (no visible overshoot).
                    if (p.Pro && trackMode && !transferMode && !sprayMode)
                    {
                        if (dx * ex > 0 && MathF.Abs(dx) > MathF.Abs(ex)) dx = ex;
                        if (dy * ey > 0 && MathF.Abs(dy) > MathF.Abs(ey)) dy = ey;
                    }
                    float jit = p.Jitter * noiseMul * (sprayMode ? 0.35f : 1f); // calmer hands while pulling a spray
                    if (jit > 0)
                    {
                        Ou(ref jitX, jit, 0.022f, dt); Ou(ref jitY, jit * 0.5f, 0.022f, dt);
                        dx += jitX * dt; dy += jitY * dt;
                    }
                    // Clicking modes: shoot when the head is under the crosshair (in Peek Practice, once the peeker plants).
                    bool settled = mode != "peek" || MathF.Sqrt(vx * vx + vy * vy) < 4f || now - visibleAt > 1.2f;
                    if (Clicking && clickAt < 0 && now - lastClickAt > Math.Max(lockPace < 1f ? 0.05f : 0.22f, ShotGap) && settled
                        && MathF.Sqrt(ex * ex + ey * ey) <= p.Tol * rDeg)
                    {
                        clickAt = now + (lockPace < 1f ? Math.Max(0.006f, Math.Max(p.Confirm, p.ConfirmMin) * lockPace)
                            : Math.Max(p.ConfirmMin, Gauss(p.Confirm, p.ConfirmSd)));
                    }
                    // Way off (e.g. a sharp reversal on a fast bot): a fresh corrective submovement.
                    if (cur == null && MathF.Sqrt(pex * pex + pey * pey) > Math.Max(3f, 6 * rDeg) && !trackMode)
                        PlanCorrection(now, ex, ey, rDeg, view, dt);
                }
                if (evalAt >= 0 && now >= evalAt && cur == null)
                {
                    evalAt = -1;
                    float err = MathF.Sqrt(ex * ex + ey * ey) + MathF.Abs(Gauss(0, 0.12f * rDeg * p.Noise));
                    if (err <= p.Tol * rDeg || (!p.Pro && now - trialStart > 3.5f))
                        clickAt = now + (lockPace < 1f ? Math.Max(0.006f, Math.Max(p.LandMin, Gauss(p.Confirm, p.ConfirmSd)) * lockPace)
                            : Math.Max(p.LandMin, Gauss(p.Confirm, p.ConfirmSd)));
                    else PlanCorrection(now, ex, ey, rDeg, view, dt);
                }
            }
        }
        else if (botMode && cur == null)
        {
            // Between enemies: drift back to the resting height.
            float gy = p.IdlePitch - cp;
            float gx = p.Hold ? Mathf.Wrap((home ?? view.ViewYaw) - view.ViewYaw, -180f, 180f) : 0;
            if (MathF.Abs(gy) > 0.4f || MathF.Abs(gx) > 0.4f) cur = new Move { T0 = now, Mt = p.Hold ? 0.45f + MathF.Abs(gx) / 30f : 0.35f, Dx = gx, Dy = gy };
        }

        // ---- execute the current minimum-jerk submovement ----
        if (cur != null)
        {
            float tau = Math.Clamp((now - cur.T0) / cur.Mt, 0, 1);
            float s = MinJerk(tau), sb = 16f * tau * tau * (1 - tau) * (1 - tau); // bow: smooth bump, zero speed at both ends
            dx += cur.Dx * (s - cur.SPrev) + cur.BowX * (sb - cur.BPrev);
            dy += cur.Dy * (s - cur.SPrev) + cur.BowY * (sb - cur.BPrev);
            cur.SPrev = s; cur.BPrev = sb;
            if (cur.PremTau >= 0 && tau >= cur.PremTau) { cur.PremTau = -1; clickAt = now; }
            if (tau >= 1)
            {
                bool wasPrimary = cur.Primary;
                cur = null;
                idleSince = now;
                if (locked && (!botMode || visible))
                {
                    if (wasPrimary)
                    {
                        primaryDone = true;
                        pursuit = !staticTargets;
                        if (p.NoMicro && Clicking) clickAt = now + (float)rng.NextDouble() * 0.02f;
                        else if (!pursuit && !sprayMode) Land(now, ex, ey, rDeg);
                    }
                    else if (!pursuit && !sprayMode) Land(now, ex, ey, rDeg);
                }
            }
        }
        // Watchdog: a static trial with nothing scheduled looks again.
        if (locked && staticTargets && !sprayMode && primaryDone && cur == null && evalAt < 0 && clickAt < 0 && missCheckAt < 0 && now - idleSince > 0.5f)
        { evalAt = now; idleSince = now; }

        // ---- tremor (always) ----
        float trem = p.Tremor * noiseMul;
        Ou(ref tremX, trem, 0.02f, dt); Ou(ref tremY, trem, 0.02f, dt);
        dx += tremX * dt; dy += tremY * dt;

        // ---- degrees → integer mouse counts (+y = down) ----
        float ox = 0, oy = 0;
        if (!float.IsFinite(dx) || !float.IsFinite(dy) || !(k > 0))
        {
            // never hand the game a non-finite mouse move: drop this frame's motion and the noise state
            dx = dy = 0; tremX = tremY = jitX = jitY = 0; cur = null;
            if (!(k > 0)) return (Vector2.Zero, false, false);
        }
        else
        {
            cntX += dx / k; cntY += -dy / k;
            if (!float.IsFinite(cntX) || !float.IsFinite(cntY)) cntX = cntY = 0;
            ox = MathF.Truncate(cntX); oy = MathF.Truncate(cntY);
            cntX -= ox; cntY -= oy;
        }
        // ---- trigger ----
        // The drill can forbid the shot (bait / airborne / still moving): drop any click queued before the opening,
        // so the first allowed shot is always aimed afresh instead of a stale click landing in a wall.
        if (!mayFire) { clickAt = -1; missCheckAt = -1; }
        bool held = false;
        if (mayFire && clickAt >= 0 && now >= clickAt && now - lastClickAt >= ShotGap && locked)
        {
            // The shot leaves with THIS frame's mouse movement already applied. The drill moved its targets before
            // the sim ran this frame and the bullet is traced against that same position, so the pro validates
            // against the target's current angle (a look-ahead lead would fire ahead of a moving head and miss).
            float postYaw = cy + ox * k, postPitch = cp - oy * k;
            float leadX = 0f, leadY = 0f;
            if (!p.Pro) (_, _, leadX, leadY) = Perceived(now);
            float eY = Mathf.Wrap((tYaw + leadX * dt) - postYaw, -180f, 180f);
            float eP = (tPitch + leadY * dt) - postPitch;
            // The head we aimed at must still be there: if it expired while the flick was in flight it already
            // respawned somewhere else and the shot would fly into empty space.
            bool stillThere = Session(view)?.Mode.TargetAlive(lockId) ?? true;
            bool hitsFocus = stillThere && (Session(view)?.Mode.FocusShotHits(lockId, view.Eye,
                PlayerView.Dir(postYaw, postPitch)) ?? true);
            if (stillThere && hitsFocus && MathF.Sqrt(eY * eY + eP * eP) <= p.Tol * rDeg)
            {
                press = true; held = true; clickAt = -1; lastClickAt = now; lastShotAt = now;
                missCheckAt = staticTargets ? now + 0.06f : -1;
            }
            else
            {
                clickAt = -1; // the aim drifted: look again instead of wasting the shot
                // The head was alive but another hitbox clipped this exact ray. Settle the small residual error
                // instead of repeating the same click at the same offset until the head expires.
                if (stillThere && !hitsFocus && cur == null) PlanCorrection(now, ex, ey, rDeg, view, dt);
            }
        }
        if (missCheckAt >= 0 && now >= missCheckAt)
        {
            missCheckAt = -1;
            if (locked && focus is { } fm)
            {
                if (fm.Id == lockId) { if (evalAt < 0 && cur == null) evalAt = now + Math.Max(0.03f, Gauss(p.Lat, p.LatSd) * slowMul); } // missed: look again, correct, re-click
                else if (gridMode) Lock(fm, now, view); // our target is gone (hit): go for the nearest one
            }
        }
        if (trackMode && !sfMode) held = focus != null; // the sens finder scores tracking without the trigger
        if (transferMode) held = locked && primaryDone || (firing && focus != null);
        if (sprayMode)
        {
            if (!firing && locked && primaryDone && now >= restUntil && MathF.Sqrt(ex * ex + ey * ey) <= 1.5f * rDeg)
            { firing = true; burstStart = now; burstUntil = now + Gauss(p.Burst, 0.05f); }
            if (firing && now >= burstUntil) { firing = false; restUntil = now + Gauss(0.7f, 0.1f); }
            held = firing;
            press = firing && now - burstStart < 1e-4f;
        }
        else if (transferMode) { firing = held; }
        if (!mayFire) { held = false; press = false; firing = false; }

        return (new Vector2(ox, oy), held, press);
    }

    float idleSince, visibleAt;
    float? home;
    int sfLastId = int.MinValue;
    Vector3 sfLastPoint;

    /// <summary>A submovement just ended: if it landed on the target, click after the confirmation delay
    /// (skilled players commit to the click as the correction lands); otherwise look again after the feedback latency.</summary>
    void Land(float now, float ex, float ey, float r)
    {
        float err = MathF.Sqrt(ex * ex + ey * ey) + MathF.Abs(Gauss(0, 0.12f * r * p.Noise));
        if (Clicking && err <= p.Tol * r)
            clickAt = now + (lockPace < 1f ? Math.Max(0.006f, Math.Max(p.LandMin, Gauss(p.Confirm, p.ConfirmSd)) * lockPace)
                : Math.Max(p.LandMin, Gauss(p.Confirm, p.ConfirmSd)));
        else
        {
            evalAt = now + Math.Max(lockPace < 1f ? 0.02f : 0.03f, Gauss(p.Lat, p.LatSd) * slowMul * lockPace);
        }
    }
    bool Clicking => !trackMode && !sprayMode && !transferMode;

    static float MinJerk(float t) => t * t * t * (10 - 15 * t + 6 * t * t);

    /// <summary>Ornstein-Uhlenbeck noise (stationary SD sigma, correlation time tau), exact discretization: stable for
    /// any frame time. (The explicit Euler step x += −x/tau·dt diverged once dt &gt; 2·tau = 40 ms, e.g. a dev
    /// --sftimescale 2 run below 50 FPS: the view went to NaN, "non-finite Vector3" / "det == 0" errors.)</summary>
    void Ou(ref float x, float sigma, float tau, float dt)
    {
        if (sigma <= 0 || !float.IsFinite(x)) { x = 0; if (sigma <= 0) return; }
        if (dt <= 0) return;
        float decay = MathF.Exp(-dt / tau);
        x = x * decay + sigma * MathF.Sqrt(Math.Max(0f, 1f - decay * decay)) * Gauss(0, 1);
    }

    /// <summary>Recoil climb rate (deg/s) of the weapon's vertical pattern at time t into the spray.</summary>
    float Climb(float t)
    {
        if (t <= 0 || weapon == null) return 0;
        float a = WeaponDef.Lerp(weapon.Pitch, t * weapon.Rps), b = WeaponDef.Lerp(weapon.Pitch, Math.Max(0, t - 0.03f) * weapon.Rps);
        return (a - b) / 0.03f;
    }

    /// <summary>Pro previews: pace needed to clear an expiring head within its deadline budget (1 = normal
    /// human-pro pace, smaller = the drill is about to lose a head and the pro commits faster).</summary>
    float PaceFor(AimFocus f, float now, PlayerView view)
    {
        if (!p.Pro || f.Budget <= 0f) return 1f;
        var (ty, tp) = Angles(view.Eye, f.Point);
        float ex = Mathf.Wrap(ty - view.ViewYaw, -180f, 180f), ey = tp - view.ViewPitch;
        float A = MathF.Sqrt(ex * ex + ey * ey);
        float rDeg = Mathf.RadToDeg(MathF.Atan2(f.Radius, Math.Max(0.1f, view.Eye.DistanceTo(f.Point))));
        float id = MathF.Log2(1 + A / (2 * Math.Max(0.2f, rDeg)));
        float react = trackMode || transferMode ? 0f
            : lastShotAt >= 0 && now - lastShotAt < 0.8f ? Math.Max(0.1f, p.RtPred) : p.Rt;
        float mt = transferMode ? Math.Max(0.04f, (0.026f + 0.023f * id) * 0.42f)
            : trackMode ? Math.Max(0.05f, (p.MtA + p.MtB * id) * 0.62f)
            : Math.Max(0.08f, p.MtA + p.MtB * id);
        float confirm = Clicking ? Math.Max(p.LandMin, p.Confirm) : 0f;
        float est = react + mt + confirm;
        // Frame quantisation applies to every stage, and a drifting head still needs a short pursuit settle before
        // the click. Reaction + movement + pursuit + confirm can add ~100 ms on top of the Fitts estimate; reserve
        // that time explicitly instead of clamping to the normal pace and losing the head by one or two frames.
        return est <= 1e-4f ? 1f : Math.Clamp((f.Budget * 0.88f - 0.10f) / est, 0.10f, 1f);
    }

    void Lock(AimFocus f, float now, PlayerView view)
    {
        locked = true;
        lockId = f.Id;
        lockPoint = f.Point;
        lockPace = PaceFor(f, now, view);
        cur = null; evalAt = -1; clickAt = -1; missCheckAt = -1;
        primaryDone = false; pursuit = false; prefired = false;
        trialStart = now;
        firing = firing && transferMode;
        hist.Clear();
        visible = !botMode || (Session(view)?.LineOfSight(view.Eye, f.Point) ?? true);
        visibleAt = now;
        var (ty, tp) = Angles(view.Eye, f.Point);
        bool predictable = gridMode || (mode == "spider" && MathF.Abs(ty) < 1f && MathF.Abs(tp) < 1f) || transferMode;
        float baseReact = predictable ? Gauss(p.RtPred, p.RtSd * 0.7f) * slowMul : Gauss(p.Rt, p.RtSd);
        reactUntil = now + (lockPace < 1f ? Math.Max(0.035f, baseReact * lockPace) : Math.Max(0.1f, baseReact));
        if (p.Pro && (trackMode || transferMode)) reactUntil = now; // continuous pursuit / spray drag: no second reaction
        // A pro anticipates the next head inside a continuous drill (kill one, switch to the next): a short visual
        // re-acquisition (RtPred), not a full reaction. A fresh engagement after a real pause (a new round, a reflex
        // pop-up) reads the target again from scratch.
        else if (p.Pro && lastShotAt >= 0 && now - lastShotAt < 0.8f)
            reactUntil = now + Math.Max(lockPace < 1f ? 0.03f : 0.1f, p.RtPred * slowMul * lockPace);
        // A corner duel is pre-aimed before the swing: at high ranks the preview confirms the head as it appears,
        // rather than waiting out the reaction of an unanticipated target after it is already exposed.
        if (p.Pro && botDuel && tier >= 2) reactUntil = now + (tier >= 3 ? 0.02f : Math.Max(0.06f, p.RtPred));
    }

    void Unlock()
    {
        locked = false; visible = false;
        lockPace = 1f;
        cur = null; evalAt = -1; clickAt = -1; missCheckAt = -1;
        primaryDone = false; pursuit = false;
        firing = false;
    }

    /// <summary>Error and target angular velocity as perceived at time tq (visual delay).</summary>
    (float Ex, float Ey, float Vx, float Vy) Perceived(float tq)
    {
        if (hist.Count == 0) return (0, 0, 0, 0);
        int i = hist.Count - 1;
        while (i > 0 && hist[i].T > tq) i--;
        var a = hist[i];
        int j = i;
        while (j > 0 && a.T - hist[j].T < 0.05f) j--;
        var b = hist[j];
        float dtv = a.T - b.T;
        float vx = 0, vy = 0;
        if (dtv > 0.01f && a.Id == b.Id)
        {
            vx = Mathf.Wrap(a.TYaw - b.TYaw, -180f, 180f) / dtv;
            vy = (a.TPitch - b.TPitch) / dtv;
        }
        // Own motion since then is known (efference copy): the delayed error is shifted by the crosshair travel, and the
        // target is extrapolated over the visual delay (humans predict smooth motion; "predict" = how well).
        var last = hist[^1];
        float ownX = (last.TYaw - last.Ex) - (a.TYaw - a.Ex), ownY = (last.TPitch - last.Ey) - (a.TPitch - a.Ey);
        float lead = p.Predict * Math.Max(0, last.T - a.T);
        return (a.Ex - Mathf.Wrap(ownX, -180f, 180f) + vx * lead, a.Ey - ownY + vy * lead, vx, vy);
    }

    /// <summary>How far the view drifts (yaw, pitch) while a submovement of this length is in flight: the recoil
    /// recovers under the crosshair. The bullet leaves with the view, so the movement has to aim where the shot
    /// will go, not where the crosshair is now.</summary>
    Vector2 RecoilDrift(float seconds, PlayerView view)
    {
        if (Session(view)?.Gun is not { } gun) return Vector2.Zero;
        var (rp, ry) = gun.RecoilAfter(seconds);
        return new Vector2(view.RecoilYaw - ry, view.RecoilPitch - rp);
    }

    /// <summary>Recoil at the click frame, not at the end of the planned duration: the submovement is executed in
    /// whole frames (it lands on the first frame past <paramref name="seconds"/>) and the click cannot go before
    /// ClickGap has elapsed since the last shot. The heat recovers once per frame until the trigger is pulled.</summary>
    float ClickLead(float seconds, float dt, float now)
    {
        float n = MathF.Ceiling(MathF.Max(0f, seconds) / dt - 1e-3f);
        if (Clicking) n = MathF.Max(n, MathF.Ceiling(MathF.Max(0f, lastClickAt + ShotGap - now) / dt - 1e-3f));
        return MathF.Max(1f, n) * dt;
    }

    void PlanPrimary(float now, float ex, float ey, float r, PlayerView view, float dt)
    {
        // Moving target: aim where it will be at the end of the movement.
        var (_, _, vx, vy) = Perceived(now - 0.05f);
        float A0 = MathF.Sqrt(ex * ex + ey * ey);
        float mt = Mt(A0, r);
        float gx = ex, gy = ey;
        if (!staticTargets) { gx += vx * mt * 0.9f; gy += vy * mt * 0.9f; }
        // The recoil recovers while the arm is moving: lead it, like a player who pulls the view down as it rises.
        var drift = RecoilDrift(ClickLead(mt, dt, now), view);
        gx += drift.X; gy += drift.Y;
        float A = MathF.Sqrt(gx * gx + gy * gy);
        if (A < 0.6f * r && !sprayMode)
        {
            // Already on it: no flick, just confirm.
            primaryDone = true; pursuit = !staticTargets;
            if (!pursuit) evalAt = now + Math.Max(lockPace < 1f ? 0.02f : 0.03f, Gauss(p.Lat, p.LatSd) * lockPace);
            return;
        }
        float ux = A > 0 ? gx / A : 1, uy = A > 0 ? gy / A : 0;
        float gain = Gauss(p.Gain * GainMul, p.GainSd * Math.Max(1, noiseMul));
        // Low sens: wide flicks are arm-limited and fall shorter than small ones.
        if (rho < 1) gain *= 1 - 0.4f * MathF.Log(1 / rho) * Math.Min(1f, A / 40f);
        float perp = Gauss(0, p.Dir * A * noiseMul);
        var m = new Move { T0 = now, Mt = mt, Primary = true };
        m.Dx = gx * gain - uy * perp;
        m.Dy = gy * gain + ux * perp + (p.EndDrop > 0 ? -Gauss(p.EndDrop, 0.2f * p.EndDrop) : 0);
        if (p.Bow > 0)
        {
            // Wrist arc: bulge perpendicular to the path, sagging downward.
            float nx = -uy, ny = ux;
            if (ny > 0) { nx = -nx; ny = -ny; }
            float b = Gauss(p.Bow, p.Bow * 0.2f) * A;
            m.BowX = nx * b; m.BowY = ny * b;
        }
        if (p.Premature > 0 && Clicking && rng.NextDouble() < p.Premature)
            m.PremTau = 0.62f + 0.2f * (float)rng.NextDouble();
        cur = m;
    }

    void PlanCorrection(float now, float ex, float ey, float r, PlayerView view, float dt)
    {
        float noise = 0.12f * r * p.Noise;
        float mt = Math.Max(0.07f, (0.07f + 0.03f * MathF.Log2(1 + MathF.Sqrt(ex * ex + ey * ey) / (2 * Math.Max(0.15f, r)))) * slowMul * Gauss(1, 0.1f * p.Noise));
        if (lockPace < 1f) mt = Math.Max(0.025f, mt * lockPace);
        var drift = RecoilDrift(ClickLead(mt, dt, now), view);
        float px = ex + drift.X + Gauss(0, noise), py = ey + drift.Y + Gauss(0, noise);
        float E = MathF.Sqrt(px * px + py * py);
        float gain = Gauss(p.CGain * MathF.Pow(rho, 0.3f), p.CGainSd * Math.Max(1, noiseMul));
        float perp = Gauss(0, 0.1f * E * noiseMul * p.Noise);
        float ux = E > 0 ? px / E : 1, uy = E > 0 ? py / E : 0;
        cur = new Move
        {
            T0 = now,
            Mt = mt,
            Dx = px * gain - uy * perp,
            Dy = py * gain + ux * perp,
        };
        if (p.Premature > 0 && Clicking && rng.NextDouble() < p.Premature * 0.5f) cur.PremTau = 0.7f;
    }

    float Mt(float A, float r)
    {
        float id = MathF.Log2(1 + A / (2 * Math.Max(0.2f, r)));
        // Low sens: wide flicks become arm-limited (slower, more so the wider they are).
        float arm = slowMul > 1 ? 1 + (slowMul - 1) * Math.Min(1.5f, A / 20f) : 1;
        float mt;
        if (p.Pro && transferMode) mt = Math.Max(0.04f, (0.026f + 0.023f * id) * 0.42f); // drag inside one bullet interval
        // In a hold-fire drill the move from one head to the next is a short adjustment, not a full flick: the pro
        // arrives early and keeps the crosshair on the head (the drill scores the time on target while firing).
        else if (p.Pro && trackMode) mt = Math.Max(0.05f, (p.MtA + p.MtB * id) * 0.62f);
        else mt = Math.Max(0.08f, (p.MtA + p.MtB * id) * arm * Gauss(1, 0.08f * p.Noise));
        if (lockPace < 1f) mt = Math.Max(0.028f, mt * lockPace);
        return mt;
    }
}
