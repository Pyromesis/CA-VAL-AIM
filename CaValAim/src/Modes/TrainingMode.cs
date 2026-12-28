using Godot;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Maps;

namespace CaValAim.Modes;

/// <summary>
/// A drill. The session owns the player, weapon, environment and HUD; the mode spawns targets/bots,
/// reacts to bullets and keeps score. Difficulty comes from <see cref="Difficulty"/> via <see cref="Tier"/>.
/// </summary>
public abstract class TrainingMode
{
    public abstract string Key { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    /// <summary>Tutorial copy is confined to the initial countdown, never repeated during play.</summary>
    public bool ShowInstructions => G is GameSession { State: GameSession.St.Countdown };
    public virtual string Category => "Aim";
    /// <summary>GitHub handle of the community member who made this drill: a COMMUNITY tag on its card and a credit
    /// line on its countdown. Null = made by the CA-VAL-AIM team.</summary>
    public virtual string? MadeBy => null;

    public virtual float Duration => 60f;
    public virtual bool Timed => true;
    public virtual bool Done => false;
    public virtual WeaponKind Weapon => WeaponKind.Vandal;
    public virtual bool SingleClick => false;

    /// <summary>True for drills that use a rifle and therefore follow the Vandal / Phantom choice in Settings.</summary>
    public virtual bool RifleSelectable => Weapon is WeaponKind.Vandal or WeaponKind.Phantom;

    /// <summary>VALORANT weapons on (the default): true unless the player turned them off in Settings.</summary>
    static bool ValorantWeaponsOn => Main.I?.Settings.ValorantWeapons != false;

    /// <summary>True when 1 / 2 / 3 switch between the big weapon, the sidearm and the knife during the run.</summary>
    public virtual bool WeaponSlots => true;

    /// <summary>The weapon this run really uses: a global weapon picked in the menu / pause menu, otherwise the drill's
    /// own weapon or (for rifle drills) the player's primary rifle — or the weaponless trainer gun when VALORANT
    /// weapons are off (drills with no gun stay gun-less).</summary>
    public WeaponKind SelectedWeapon
    {
        get
        {
            WeaponKind chosen;
            if (Weapon == WeaponKind.None || !WeaponSlots) chosen = Weapon;
            else if (Main.I is { } app && app.Settings.WeaponOverride is var pick && pick >= 0 && pick < Weapons.AllPlayable.Length)
                chosen = Weapons.AllPlayable[pick].Kind;
            else if (!RifleSelectable) chosen = Weapon;
            else chosen = Main.I is { } app2 ? app2.PrimaryRifle : WeaponKind.Vandal;
            return Weapons.TrainerOr(chosen, ValorantWeaponsOn);
        }
    }

    /// <summary>Bottomless magazine: pure aim drills never make you reload.</summary>
    public virtual bool InfiniteAmmo => true;
    /// <summary>Reloads never run dry (bot drills keep real magazines + reloads but can't run out).</summary>
    public virtual bool InfiniteReserve => true;

    /// <summary>
    /// Drills that simulate a real match (spray control/transfer, deathmatch and every exercise on a VALORANT map).
    /// They always use a real magazine and camera climb, whatever the global ammo/recoil settings say: those settings
    /// would change the drill the player is meant to reproduce.
    /// </summary>
    public virtual bool SimulatesMatch => false;
    public bool ForcedRealAmmo => SimulatesMatch;
    public bool ForcedRecoil => SimulatesMatch;

    /// <summary>0 = real magazines/reserve, 1 = infinite. Drill default unless the player overrode it; match
    /// simulations ignore the override. The weaponless trainer gun always has infinite ammo (a plain aim trainer
    /// never reloads), even in match simulations.</summary>
    public bool EffectiveInfiniteAmmo => SelectedWeapon == WeaponKind.Trainer || (ForcedRealAmmo ? false : AmmoOverride switch { 1 => true, 0 => false, _ => InfiniteAmmo });
    public bool EffectiveInfiniteReserve => SelectedWeapon == WeaponKind.Trainer || (ForcedRealAmmo ? true : AmmoOverride switch { 1 => true, 0 => false, _ => InfiniteReserve });

    static int AmmoOverride => Main.I is { } app ? app.Settings.AmmoMode : -1;
    /// <summary>A tier this drill always plays at, whatever the menu's tier (Deathmatch with a chosen bot difficulty).
    /// A routine's session TierOverride still wins.</summary>
    public virtual int? PreferredTier => null;
    public virtual bool Movement => false;
    /// <summary>2D-only drill (reaction test): no world, no weapon.</summary>
    public virtual bool Is2D => false;
    /// <summary>The drill preview can show the simulated player playing it (false for drills that need a person).</summary>
    public virtual bool PreviewDemo => !Is2D;
    /// <summary>Preview only: whether the simulated player may pull the trigger right now. Drills where shooting at the
    /// wrong moment is the mistake being taught (jump / jiggle peeks, bait peeks) hold fire until the real opening.</summary>
    public virtual bool DemoMayFire => true;
    /// <summary>The drill is cleared by holding the trigger on the target (it never pulls the trigger): its score is
    /// the time on target while firing, not the shots.</summary>
    public virtual bool HoldFire => false;
    /// <summary>Clicking the card opens the drill preview first. Drills on a VALORANT map (the Map category, Flash Dodge,
    /// Sound Lock) start right away: a preview would build the whole map twice (popup + START), about double the video memory.</summary>
    public virtual bool HasPreview => Map == null;
    public virtual bool UsesHeadshots => false;
    /// <summary>null = the shooting range.</summary>
    public virtual MapSpot? Map => null;
    public virtual Vector3 StartFeet => Vector3.Zero;
    public virtual float StartYaw => 0f;
    public virtual string? Subtitle => null;
    /// <summary>The drill can adapt its difficulty per spawn to the session's <see cref="IGame.Adaptive"/> staircase.</summary>
    public virtual bool SupportsAdaptive => false;
    /// <summary>Extra solid boxes the mode adds to the range (cover, lanes, walls).</summary>
    public virtual IEnumerable<Box> ExtraSolids => Array.Empty<Box>();

    protected IGame G = null!;
    protected int Tier => G?.Tier ?? PreferredTier ?? Main.I.Tier; // ExtraSolids/Map can be read before Begin()
    /// <summary>The session's adaptive staircase when this drill supports it (null = a normal fixed-tier run).</summary>
    protected Staircase? Adapt => SupportsAdaptive ? G?.Adaptive : null;
    protected Random Rng => G.Rng;
    protected float Now => G.Now;

    public int Score, Shots, Hits, Kills, HeadHits, Deaths;

    /// <summary>What the player should be aiming at right now (recorded every frame for the aim coach).</summary>
    public virtual AimFocus? Focus => null;
    /// <summary>Is the target with this id still on the range? Drills whose heads expire give every spawn a new id,
    /// so the answer is false as soon as the head is gone (the drill preview uses it to never shoot at a stale head).</summary>
    public virtual bool TargetAlive(int id) => true;
    /// <summary>Would this exact ray hit the focused target before anything else? Multi-target expiring drills use it
    /// in the preview so a near-edge occlusion never spends the shot on the wrong head.</summary>
    public virtual bool FocusShotHits(int id, Vector3 origin, Vector3 direction) => true;
    /// <summary>Feet of the enemies still to be found (map drills): the guide draws the walk to the nearest one while none
    /// is in sight (Settings → Guide line, <see cref="GameSession"/>.GuideSession.cs).</summary>
    public virtual IEnumerable<Vector3> GuideTargets => Array.Empty<Vector3>();
    /// <summary>Zone the last bullet hit (set by modes in OnBullet; None = miss).</summary>
    public HitZone LastShotZone = HitZone.None;
    protected static int IdOf(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
    protected void Event(string kind, float a = 0, float b = 0) => G.Event(kind, a, b);

    /// <summary>Angular distance (deg) from the crosshair to a point.</summary>
    protected float AngleFromCrosshair(Vector3 p) => G.View.AngleTo(p);

    /// <summary>Largest angle (deg) between the crosshair and an enemy's head at first sight that still counts as crosshair
    /// placement. Enemies further out (beside or behind you) are a positioning problem, not placement: not graded.</summary>
    public const float SeenMaxDeg = 60f;

    /// <summary>Records that a bot became visible: crosshair placement error and its vertical part (+ = too high).
    /// Sightings beyond <see cref="SeenMaxDeg"/> are not recorded.</summary>
    protected void SeenEvent(Vector3 head)
    {
        if (G.View.AngleTo(head) > SeenMaxDeg) return;
        var d = (head - G.View.Eye).Normalized();
        float pitchT = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(d.Y, -1, 1)));
        Event("bot_seen", G.View.AngleTo(head), G.View.ViewPitch - pitchT);
    }
    public readonly List<float> KillTimes = new();
    /// <summary>Kill banner state shown by the HUD: multi-kill count and remaining time.</summary>
    public (int Count, float Time) KillBanner;
    int streak;
    float lastKillAt = -99f;

    /// <summary>Binds the mode to its session before the environment is built, so <see cref="ExtraSolids"/> and
    /// <see cref="Map"/> already see the session's tier (a routine's tier override).</summary>
    public void Attach(IGame game) => G = game;

    public void Begin(IGame game)
    {
        G = game;
        Setup();
    }

    protected virtual void Setup() { }

    /// <summary>Called every running frame (after movement, before bullets).</summary>
    public abstract void Update(float dt);

    /// <summary>
    /// A bullet was fired along <paramref name="dir"/>. Return the distance to whatever the mode's targets
    /// absorbed it at, or +inf if it missed everything (the session then places a wall impact).
    /// </summary>
    public virtual float OnBullet(Vector3 origin, Vector3 dir, bool accurate) => float.PositiveInfinity;

    /// <summary>The player was killed by a bot.</summary>
    public virtual void OnPlayerDied() { }

    /// <summary>Left-side HUD lines (state, prompts).</summary>
    public virtual IEnumerable<string> HudLines() => Adapt is { } a ? new[] { AdaptiveLine(a) } : Array.Empty<string>();
    protected static string AdaptiveLine(Staircase a) => Loc.Spanish
        ? $"Nivel {Difficulty.LevelName(a.Level)} ({a.Level:0.0}) · se ajusta a {a.TargetHitRate * 100:0}% de aciertos"
        : $"Level {Difficulty.LevelName(a.Level)} ({a.Level:0.0}) · adapts to {a.TargetHitRate * 100:0}% hits";
    /// <summary>Centre prompt (e.g. "Keep strafing").</summary>
    public virtual string? Prompt => null;
    /// <summary>Live state rather than tutorial copy (for example the respawn countdown).</summary>
    public virtual string? StatusPrompt => null;
    /// <summary>Custom 2D drawing on the HUD canvas (reaction test, etc.).</summary>
    /// <summary>Visible aim target in screen pixels; non-aim games never expose an answer through the guide.</summary>
    public virtual (Vector2 Point, float Radius)? AimGuide2D(Vector2 size) => null;

    public virtual void Draw2D(CanvasItem canvas, Vector2 size) { }

    public virtual float Accuracy => Shots == 0 ? 0 : (float)Hits / Shots;

    public virtual IEnumerable<(string Label, string Value)> ResultLines()
    {
        yield return ("Accuracy", $"{Accuracy * 100:0.0}%  ({Hits}/{Shots})");
        if (Kills > 0) yield return ("Kills", Kills.ToString());
        if (KillTimes.Count > 0) yield return ("Avg time to kill", $"{KillTimes.Average():0} ms");
        if (UsesHeadshots && Hits > 0) yield return ("Headshot %", $"{100f * HeadHits / Hits:0}%");
        if (AdaptiveResult() is { } ar) yield return ar;
    }

    /// <summary>Adaptive runs: the level the player held at the target hit rate.</summary>
    protected (string Label, string Value)? AdaptiveResult()
    {
        if (Adapt is not { } a) return null;
        float lv = a.Threshold >= 0 ? a.Threshold : a.Level;
        return ($"Level at {a.TargetHitRate * 100:0}% hits", $"{Difficulty.LevelName(lv)} ({lv:0.0}) · {a.HitRate * 100:0}% of {a.Trials}");
    }

    /// <summary>Numbers this drill adds to its run record (<see cref="RunRecord.Metrics"/>), e.g. the reaction tests'
    /// per-category statistics; stored with the coach's metrics and read back by the stats screens.</summary>
    public virtual IEnumerable<(string Key, float Value)> ExtraMetrics() => Array.Empty<(string, float)>();

    /// <summary>Extra buttons on the results screen (e.g. the sens finder's "Use this sens").</summary>
    public virtual IEnumerable<(string Label, Action Act)> ResultButtons() => Array.Empty<(string, Action)>();
    /// <summary>False for drills whose score/badge mean nothing (Sens Finder): the results screen hides them.</summary>
    public virtual bool ShowScore => true;
    /// <summary>Dev-only hint for the simulated player (--simaim): "static" (still targets), "bot" (agents that move),
    /// "track" (hold on a moving target) or "spray". Empty = guessed from the mode key.</summary>
    public virtual string SimKind => "";

    /// <summary>Which rank tier this result matches (-1 = below Rookie).</summary>
    public virtual int Badge() => -1;

    protected static float Median(IReadOnlyList<float> v)
    {
        if (v.Count == 0) return float.PositiveInfinity;
        var s = v.OrderBy(x => x).ToArray();
        return s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2f;
    }

    public RunRecord MakeRecord(float sens) => new()
    {
        Mode = Key,
        When = DateTime.Now,
        Score = Score,
        Accuracy = Accuracy,
        Hits = Hits,
        Shots = Shots,
        Kills = Kills,
        AvgKillMs = KillTimes.Count > 0 ? KillTimes.Average() : 0,
        HeadshotPct = UsesHeadshots && Hits > 0 ? (float)HeadHits / Hits : -1,
        Sens = sens,
        Tier = Tier,
        Badge = Badge(),
        Map = Map?.Key ?? "",
    };

    protected float R(float a, float b) => a + (float)Rng.NextDouble() * (b - a);

    /// <summary>Records a kill: stats, multi-kill sound and banner like Valorant (rising pitch 1–5).</summary>
    protected void RegisterKill(float spawnTime, bool headshot)
    {
        Kills++;
        KillTimes.Add((Now - spawnTime) * 1000f);
        Event("kill", KillTimes[^1], headshot ? 1 : 0);
        streak = Now - lastKillAt < 5f ? Math.Min(5, streak + 1) : 1;
        lastKillAt = Now;
        G.Sound("kill" + streak, 0.9f);
        KillBanner = (streak, 1.4f);
    }

    public void TickBanner(float dt)
    {
        if (KillBanner.Time > 0) KillBanner.Time -= dt;
    }

    /// <summary>Lowest pitch that keeps a target fully above the floor.</summary>
    protected static float MinPitch(float eyeY, float dist, float radius) =>
        Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp((radius + 0.2f - eyeY) / dist, -1f, 1f)));
}
