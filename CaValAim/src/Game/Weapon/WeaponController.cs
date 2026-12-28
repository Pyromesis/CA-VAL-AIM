using Godot;
using CaValAim.Core;

namespace CaValAim.Game.Weapon;

/// <summary>
/// Gun logic modelled on Riot's documented recoil system:
/// - Full auto at the real fire rate (Vandal 9.75 rps; ADS ×0.9), semi-auto for Sheriff/Operator.
/// - "Heat" = fractional bullet index into the per-bullet pitch/spread tables; it decays when you stop
///   (reset time ≈ RecoveryTime·√heat: 1 shot 0.375 s, longer with the 25/30-round fixed patterns), and grows less for
///   slow taps (Tap Efficiency). Reconstructed guns drift to one side with a 10% swap chance after the protected
///   bullets; the Vandal and Phantom play their real, fixed spray pattern instead.
/// - The camera follows the recoil (k = 1), and drifts back as heat decays, like the real game.
/// - Spread: per-bullet error + movement error; standing shots bunch to the centre, moving shots are uniform.
/// </summary>
public sealed class WeaponController
{
    public WeaponDef Def { get; private set; }
    /// <summary>Pause menu option: off means the camera no longer climbs with the spray; the error cone remains.</summary>
    public bool RecoilOn = true;
    /// <summary>Drill preview only: a perfectly controlled weapon. The random error cone is dropped (the recoil pattern,
    /// its compensation and the chart stay exactly the same), so the demo shows the optimal line instead of the dice roll.</summary>
    public bool Precision;
    public int Ammo, Reserve;
    public float ReloadLeft;
    public bool Reloading => ReloadLeft > 0;
    public bool Scoped;
    public float EquipLeft;

    float heat, yawHeat, lastShot = -99f, nextShotAt;
    bool triggerWasDown;
    bool bottomless;
    int sprayShots;
    int side = -1;           // reconstructed patterns: which way the drift starts
    float sideBlend = -1;
    float crouchMul = 1f, runMul = 1f;   // the multipliers of the last applied recoil
    public float SpreadNow;  // current error cone (degrees) — for the crosshair firing-error lines
    public float Heat => heat;
    public event Action? Fired;
    readonly List<(Vector3 Dir, bool Accurate)> shots = new();

    public WeaponController(WeaponDef def)
    {
        Def = def;
        Ammo = def.Mag;
        Reserve = def.Reserve;
        side = def.Kind == WeaponKind.Phantom ? 1 : -1;
        sideBlend = side;
    }

    /// <summary>New round / respawn: no leftover recoil.</summary>
    public void ResetRecoil()
    {
        heat = yawHeat = 0;
        sprayShots = 0;
        triggerWasDown = false;
        lastShot = -99f;
        nextShotAt = 0;
        side = Def.Kind == WeaponKind.Phantom ? 1 : -1;
        sideBlend = side;
    }

    public void StartReload(bool infinite)
    {
        if (Reloading || Ammo >= Def.Mag || (!infinite && Reserve <= 0)) return;
        ReloadLeft = Def.Reload;
        Scoped = false;
    }

    /// <summary>
    /// Advances the gun one frame and returns the bullets fired (origin = eye, normalized directions).
    /// Applies recoil to <paramref name="view"/>.
    /// </summary>
    public IReadOnlyList<(Vector3 Dir, bool Accurate)> Tick(float now, float dt, PlayerView view, Mover mover, Random rng,
        bool triggerHeld, bool triggerPressed, bool bottomlessMag, bool infiniteAmmo, bool movementMode)
    {
        shots.Clear();
        bottomless = bottomlessMag;
        if (EquipLeft > 0) EquipLeft -= dt;

        // Reload
        if (Reloading)
        {
            ReloadLeft -= dt;
            if (ReloadLeft <= 0)
            {
                int need = Def.Mag - Ammo;
                int take = infiniteAmmo ? need : Math.Min(need, Reserve);
                Ammo += take;
                if (!infiniteAmmo) Reserve -= take;
            }
        }

        bool wantShot = Def.Auto ? triggerHeld : triggerPressed;
        // An empty or unequipped weapon still settles even if the trigger is held.
        if (!wantShot || Reloading || EquipLeft > 0 || Ammo <= 0)
        {
            // Exact solution of dh/dt = -2 sqrt(h) / recovery. Euler made low-FPS
            // players recover earlier and changed the rhythm of accurate taps.
            heat = Recover(heat, dt, Def.RecoveryTime);
            yawHeat = Recover(yawHeat, dt, Def.RecoveryTime);
            if (heat <= 0f) sprayShots = 0;
        }

        float interval = Def.Interval / (Scoped && !Def.Sniper ? Def.AdsRpsMul : 1f);
        ApplyViewRecoil(view, mover, movementMode);
        if (wantShot && !Reloading && EquipLeft <= 0)
        {
            if (Ammo <= 0) StartReload(infiniteAmmo);
            else
            {
                // Only a continuous hold keeps the fixed schedule (FPS-independent auto fire);
                // a fresh press fires now but never sooner than the gun's interval after the last shot.
                if (!triggerWasDown || nextShotAt < now - interval) nextShotAt = Mathf.Max(nextShotAt, now);
                int guard = 0;
                while (now >= nextShotAt && Ammo > 0 && guard++ < 4)
                {
                    var first = FireOne(nextShotAt, view, mover, rng, movementMode);
                    shots.Add(first);
                    // Shotguns: the other pellets of the same shell, spread around the first one's direction.
                    for (int pi = 1; pi < Def.Pellets; pi++) shots.Add((PlayerView.Spread(first.Item1, Def.PelletSpread, rng, uniform: true), first.Item2));
                    ApplyViewRecoil(view, mover, movementMode);
                    nextShotAt += interval;
                    if (!Def.Auto) { nextShotAt = now + interval; break; }
                }
                if (Ammo == 0) StartReload(infiniteAmmo);
            }
        }

        // Side swap blends over YawSwitchTime. Fixed patterns (Vandal, Phantom) carry their own signed drift.
        triggerWasDown = Def.Auto && triggerHeld && !Reloading;
        if (!Def.FixedRecoil)
            sideBlend = Mathf.MoveToward(sideBlend, side, dt * 2f / Def.YawSwitchTime);

        ApplyViewRecoil(view, mover, movementMode);
        SpreadNow = CurrentError(mover, movementMode);
        return shots;
    }

    internal static float Recover(float value, float dt, float recovery)
    {
        float root = Mathf.Max(0f, Mathf.Sqrt(Mathf.Max(0f, value)) - Mathf.Max(0f, dt) / recovery);
        return root * root;
    }

    void ApplyViewRecoil(PlayerView view, Mover mover, bool movementMode)
    {
        crouchMul = mover.Crouching && mover.Speed < 0.5f ? 0.85f : 1f;
        runMul = movementMode && mover.Speed > mover.WalkMax ? 1.8f : 1f;
        view.RecoilPitch = RecoilOn ? WeaponDef.Lerp(Def.Pitch, heat) * runMul : 0f;
        view.RecoilYaw = !RecoilOn ? 0f : Def.FixedRecoil
            ? WeaponDef.Lerp(Def.Yaw, heat) * crouchMul
            : sideBlend * WeaponDef.Lerp(Def.Yaw, yawHeat) * crouchMul;
        viewPitchNow = view.RecoilPitch;
        viewYawNow = view.RecoilYaw;
    }

    /// <summary>The view recoil (pitch, yaw) the gun will have after <paramref name="seconds"/> of cooling down.
    /// The bullet leaves with the view, so a player (and the simulated one) has to lead the recoil's recovery:
    /// the movement has to know where the crosshair will be when the shot goes.</summary>
    public (float Pitch, float Yaw) RecoilAfter(float seconds)
    {
        if (!RecoilOn || seconds <= 0) return (viewPitchNow, viewYawNow);
        float h = Recover(heat, seconds, Def.RecoveryTime);
        float yh = Recover(yawHeat, seconds, Def.RecoveryTime);
        float pitch = WeaponDef.Lerp(Def.Pitch, h) * runMul;
        float yaw = (Def.FixedRecoil ? WeaponDef.Lerp(Def.Yaw, h) : sideBlend * WeaponDef.Lerp(Def.Yaw, yh)) * crouchMul;
        return (pitch, yaw);
    }

    float viewPitchNow, viewYawNow;

    float CurrentError(Mover mover, bool movementMode)
    {
        if (Precision || Def.Kind == WeaponKind.Trainer) return 0f; // weaponless trainer: bullets go 100% where the crosshair points (no spread, movement or landing error)
        float err;
        if (Def.Sniper) err = Scoped ? 0f : Def.FirstShotHip;
        else
        {
            err = WeaponDef.Lerp(Def.Spread, heat);
            if (Scoped) err = Mathf.Max(0.05f, err - (Def.FirstShotHip - Def.FirstShotAds));
        }
        if (mover.Crouching) err *= 0.85f;
        if (movementMode) err += mover.MovementErrorDeg(Def);
        return err;
    }

    (Vector3, bool) FireOne(float now, PlayerView view, Mover mover, Random rng, bool movementMode)
    {
        float gap = now - lastShot;
        lastShot = now;
        if (!bottomless && !Def.Melee) Ammo--; // the knife never runs out
        sprayShots++;

        // Bullet goes where the (recoiled) view points, plus the error cone.
        float err = CurrentError(mover, movementMode);
        bool moving = movementMode && !mover.Accurate;
        var dir = PlayerView.Spread(view.Forward, err, rng, uniform: moving);

        // Heat grows by one bullet in a spray, less for spaced taps (Tap Efficiency).
        float interval = Def.Interval;
        bool spray = gap <= 1.2f * interval;
        float add = spray || heat <= 0f ? 1f : 1f / (1f + Def.TapEfficiency * (gap - interval) / Def.RecoveryTime);
        heat = Mathf.Min(heat + add, Def.HeatCap);
        if (!Def.FixedRecoil)
        {
            yawHeat = Mathf.Min(yawHeat + (spray ? 1f : 0.5f * add), Def.Yaw.Length - 1);
            if (sprayShots > Def.ProtectedBullets && rng.NextDouble() < 0.10) side = -side;
        }

        if (Def.Bolt) Scoped = false; // bolt action: unscope after the shot
        Fired?.Invoke();
        return (dir, !moving);
    }
}
