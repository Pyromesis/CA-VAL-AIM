using Godot;
using CaValAim.Core;

namespace CaValAim.Game.Bots;

/// <summary>
/// How a bot duels (replaces the old "instant perfect kill"). Calibrated per rank tier:
/// 1. Sees you when any exposed point (head, chest, shoulders) has line of sight and you're within its field of view.
/// 2. Reacts after a human-like delay (normal distribution; faster if it already saw you this fight).
/// 3. Moves its crosshair onto your head (Fitts' law — bigger misplacement = longer settle).
/// 4. Fires the Vandal at 9.75 rps in bursts; each shot hits with a chance that decays during the spray.
/// Damage goes to your 50 shield + 100 HP, so duels are won by whoever hits first and best.
/// </summary>
public sealed class BotBrain
{
    public readonly BotCharacter Body;
    /// <summary>Combat skill. Replaceable mid-life (the deathmatch finisher eases it); the next shot / sighting uses the new one.</summary>
    public BotSkill Skill;
    readonly Random rng;
    readonly WeaponDef weapon = Weapons.Vandal;

    /// <summary>Demo corner duels: engage on the same head contact the preview player can answer, not an earlier shoulder.</summary>
    public bool HeadOnlySight;

    /// <summary>Direction the bot is holding / pre-aiming (normalized).</summary>
    public Vector3 HeldDir;
    public float HalfFovDeg = 70f;
    public bool Enabled = true;
    /// <summary>Pre-aims your position (e.g. entry after a flash): halves crosshair error.</summary>
    public bool PreAimed;
    /// <summary>Don't fire while the player is fully blinded (easy tiers in Flash Dodge).</summary>
    public bool HoldFireWhileBlind;
    /// <summary>Engage when only a shoulder is visible (higher tiers). Off = needs head or chest.</summary>
    public bool ShoulderSight = true;

    float? fireAt;
    int shot, burstLength;
    float turnAt;
    public bool BetweenBursts { get; private set; }
    public float NextShotAt => fireAt ?? float.PositiveInfinity;
    float alertUntil = -99f;
    bool hadLos;
    public bool SeesPlayer => hadLos;
    /// <summary>First contact of this life (used by reveal/flash drills).</summary>
    public float FirstSeenAt = -1f;
    /// <summary>Start of the current uninterrupted engagement; reset every time line of sight is reacquired.</summary>
    public float CurrentEngagementAt { get; private set; } = -1f;

    /// <summary>Engaged turn speed follows the same skill table as reaction and settling instead of snapping every tier
    /// at one shared rate. The limits match the navigation motors' 240–900°/s range.</summary>
    public static float TurnDegPerSec(BotSkill skill) => Mathf.Clamp(72000f / Math.Max(1f, skill.MsPerBit), 240f, 900f);

    /// <summary>Positional uncertainty of an audible event in metres. Close sounds are precise; distant sounds give a
    /// search area rather than an exact wall-through position. Nightmare still has a small non-zero error.</summary>
    public static float SoundErrorRadius(int aiLevel, float distance)
    {
        float baseRadius = aiLevel >= 5 ? .15f : Difficulty.T(aiLevel, 2.4f, 1.8f, 1.2f, .7f, .35f);
        return baseRadius * Mathf.Clamp(distance / 15f, .35f, 1.5f);
    }

    /// <summary>A deterministic (with the mode RNG) point inside the sound's uncertainty disk, without changing height.</summary>
    public static Vector3 SoundPosition(Vector3 source, Vector3 listener, int aiLevel, Random random)
    {
        float radius = SoundErrorRadius(aiLevel, source.DistanceTo(listener));
        float angle = (float)random.NextDouble() * Mathf.Tau;
        float distance = Mathf.Sqrt((float)random.NextDouble()) * radius;
        return source + new Vector3(Mathf.Cos(angle) * distance, 0, Mathf.Sin(angle) * distance);
    }

    // ---- utility effects on this bot (initiator drills); times on the session clock (g.Now) ----
    /// <summary>Fully blind until this time: can't spot, aim or shoot, and loses whatever it was engaging.</summary>
    public float BlindUntil = -1f;
    /// <summary>Seeing again but still dazed until this time (flash fade-out / partial flash): slower reaction, worse aim.</summary>
    public float DazedUntil = -1f;
    /// <summary>Nearsighted until this time (Leer, Paranoia): sees the player only within <see cref="NearsightRange"/> metres.</summary>
    public float NearsightUntil = -1f;
    public float NearsightRange = 6f;
    public bool IsBlind(float now) => now < BlindUntil;
    public bool IsDazed(float now) => now < DazedUntil;
    public bool IsNearsighted(float now) => now < NearsightUntil;

    /// <summary>A flash hit this bot: fully blind for <paramref name="fullSeconds"/>, then dazed for <paramref name="dazedSeconds"/> more.</summary>
    public void Flash(float now, float fullSeconds, float dazedSeconds)
    {
        BlindUntil = Mathf.Max(BlindUntil, now + fullSeconds);
        DazedUntil = Mathf.Max(DazedUntil, now + fullSeconds + dazedSeconds);
    }

    /// <summary>Nearsighted for <paramref name="seconds"/>: it only sees within <paramref name="range"/> metres.</summary>
    public void Nearsight(float now, float seconds, float range)
    {
        NearsightUntil = Mathf.Max(NearsightUntil, now + seconds);
        NearsightRange = range;
    }

    public BotBrain(BotCharacter body, BotSkill skill, Random rng)
    {
        Body = body;
        Skill = skill;
        this.rng = rng;
        HeldDir = Vector3.Back; // default: looking toward +Z (the player side of the range)
    }

    float Gauss(float mean, float sd)
    {
        double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
        return mean + sd * (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
    }

    static IEnumerable<Vector3> Exposure(PlayerView v)
    {
        var right = new Vector3(Mathf.Cos(Mathf.DegToRad(v.Yaw)), 0, Mathf.Sin(Mathf.DegToRad(v.Yaw)));
        yield return v.Eye;                                   // head
        yield return v.Eye + Vector3.Down * 0.45f;            // chest
        yield return v.Eye + Vector3.Down * 0.3f + right * 0.3f;
        yield return v.Eye + Vector3.Down * 0.3f - right * 0.3f;
    }

    bool headVisible;
    Vector3 visiblePoint;

    /// <summary>
    /// Line-of-sight rays are the most expensive part of a bot tick on a real map (17k collision boxes);
    /// re-trace at ~30 Hz and reuse the answer between checks. Reaction times are ≥120 ms, so a 33 ms
    /// cache is invisible in play.
    /// </summary>
    const float SightInterval = 1f / 30f;
    float lastSightCheck = -1f;
    bool losCached;

    bool CanSee(IGame g)
    {
        var eye = Body.Head;
        headVisible = false;
        if (g.Now < NearsightUntil && eye.DistanceTo(g.View.Eye) > NearsightRange) return false; // nearsighted: only close range
        bool InFov(Vector3 point)
        {
            var to = (point - eye).Normalized();
            return Mathf.RadToDeg(Mathf.Acos(Mathf.Clamp(HeldDir.Dot(to), -1, 1))) <= HalfFovDeg;
        }
        // Each exposed point has its own bearing: a shoulder at the edge of the FOV can be visible even when the
        // head is just outside it. Testing only the head's angle hid legal shoulder/chest contacts.
        headVisible = InFov(g.View.Eye) && g.LineOfSight(eye, g.View.Eye);
        if (headVisible) { visiblePoint = g.View.Eye; return true; }
        if (HeadOnlySight) return false;
        foreach (var p in Exposure(g.View).Skip(1).Take(ShoulderSight ? 3 : 1)) // chest, then shoulders
            if (InFov(p) && g.LineOfSight(eye, p)) { visiblePoint = p; return true; }
        return false;
    }

    public void Update(IGame g, float dt)
    {
        if (!Enabled || Body.Dead || g.Player.Dead)
        {
            if (hadLos) { hadLos = false; fireAt = null; shot = 0; Body.AimTarget = null; }
            return;
        }
        if (g.Now < BlindUntil)
        {
            // Flashed: loses whatever it was engaging and re-acquires from scratch afterwards (no "alert" pre-aim).
            if (hadLos) { hadLos = false; fireAt = null; shot = 0; Body.AimTarget = null; }
            alertUntil = -99f;
            return;
        }
        float now = g.Now;
        if (now < lastSightCheck) { lastSightCheck = -1f; losCached = false; } // session clock restarted
        if (now - lastSightCheck >= SightInterval)
        {
            lastSightCheck = now;
            losCached = CanSee(g);
        }
        bool los = losCached;

        if (los && !hadLos) OnLosGained(g, now);
        else if (!los && hadLos)
        {
            alertUntil = now + 1.5f;   // jiggles are pre-aimed next time, not a full reset
            shot = 0;
            fireAt = null;
            Body.AimTarget = null;
        }
        hadLos = los;
        if (!los || fireAt == null) return;

        if (now < turnAt) return;
        var to = visiblePoint - Body.Head;
        float yaw = Mathf.RadToDeg(Mathf.Atan2(to.X, -to.Z));
        float error = Mathf.Wrap(yaw - Body.FacingYaw, -180f, 180f);
        float turnRate = TurnDegPerSec(Skill);
        Body.FacingYaw += Mathf.Clamp(error, -turnRate * dt, turnRate * dt);
        // Once engaged, keep the perceived target in view while the body catches up.
        HeldDir = to.Normalized();
        Body.AimTarget = visiblePoint;

        // Easy tiers wait out your blind, then still need a full reaction before the first shot.
        if (HoldFireWhileBlind && g.Blind.FullyBlind) { fireAt = Mathf.Max(fireAt ?? now, now + Skill.ReactMs / 1000f); return; }
        if (fireAt < now - weapon.Interval * 2) fireAt = now; // never dump a backlog of shots after a hitch
        if (now >= fireAt)
        {
            if (Mathf.Abs(error) > 7f) { fireAt = now + 0.02f; return; }
            // Cached sight is for perception. Verify the current ray before committing damage.
            if (!CanSee(g)) { losCached = false; return; }
            FireShot(g);
        }
    }

    void OnLosGained(IGame g, float now)
    {
        CurrentEngagementAt = now;
        if (FirstSeenAt < 0) FirstSeenAt = now;
        bool alert = now < alertUntil;
        float react = Mathf.Max(120f, Gauss(Skill.ReactMs, Skill.ReactSd)) * (alert ? 0.6f : 1f) / 1000f;
        if (now < DazedUntil) react *= 1.8f; // still seeing spots after a flash

        var toHead = (g.View.Eye - Body.Head);
        float dist = Mathf.Max(1f, toHead.Length());
        float placement = Mathf.RadToDeg(Mathf.Acos(Mathf.Clamp(HeldDir.Dot(toHead.Normalized()), -1, 1)));
        float err = alert || PreAimed ? 0.5f * Mathf.Abs(Gauss(0, Skill.XhairErrDeg))
                                      : Mathf.Sqrt(placement * placement + Mathf.Pow(Gauss(0, Skill.XhairErrDeg), 2));
        if (now < DazedUntil) err = 2f * err + 1.5f; // dazed: worse crosshair placement
        float w = Mathf.RadToDeg(2f * Mathf.Atan(0.14f / dist)); // angular size of a head
        float settle = err <= w / 2 ? 0 : Skill.MsPerBit * Mathf.Log(err / w + 1f) / Mathf.Log(2f) / 1000f;

        BetweenBursts = false;
        turnAt = now + react;
        fireAt = turnAt + settle;
        shot = 0;
    }

    void FireShot(IGame g)
    {
        float interval = weapon.Interval;
        bool moving = Body.Velocity.Length() > 1.5f;
        float dist = Body.Head.DistanceTo(visiblePoint);
        if (shot == 0)
            burstLength = dist >= 24f ? Math.Min(Skill.Burst, 3) : Skill.Burst;
        int s = shot;
        float p = Mathf.Max(Skill.PHit1 * 0.35f, Skill.PHit1 * Mathf.Pow(Skill.Decay, s));
        if (!headVisible) p *= 0.5f; // only a shoulder/chest is exposed
        if (g.Now < DazedUntil) p *= 0.6f; // dazed after a flash
        if (moving)
        {
            if (!Skill.RunAndGun) { fireAt = g.Now + 0.05f; return; } // good players stop before shooting
            p *= 0.25f;
        }

        var target = visiblePoint;
        bool hit = rng.NextDouble() < p;
        if (hit)
        {
            double r = rng.NextDouble();
            int zone = headVisible && r < Skill.PHead1 * (s == 0 ? 1f : 0.6f) ? 0 : (rng.NextDouble() < 0.08 ? 2 : 1);
            var impact = zone == 0 ? g.View.Eye : g.View.Eye + Vector3.Down * (zone == 2 ? 1.05f : 0.45f);
            if (g.LineOfSight(Body.Head, impact))
            {
                target = impact;
                g.DamagePlayer(weapon.Damage(zone, dist), Body.Head);
            }
            else if (zone == 2 && g.LineOfSight(Body.Head, g.View.Eye + Vector3.Down * 0.45f))
            {
                target = g.View.Eye + Vector3.Down * 0.45f;
                g.DamagePlayer(weapon.Damage(1, dist), Body.Head);
            }
        }
        else
        {
            // A miss lands near you (tracer flies past).
            target += new Vector3(R(-0.6f, 0.6f), R(-0.4f, 0.5f), R(-0.6f, 0.6f));
        }
        Body.ShootFx(target);
        g.SoundAt("enemyshot", Body.Head, maxRange: 60f, floor: 0.6f);

        BetweenBursts = false;
        shot++;
        fireAt = Math.Max(g.Now + interval * 0.25f, fireAt!.Value + interval);
        if (shot >= burstLength)
        {
            shot = 0;
            BetweenBursts = true;
            fireAt = g.Now + Math.Max(interval, Skill.GapMs / 1000f);
        }
    }

    float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
}
