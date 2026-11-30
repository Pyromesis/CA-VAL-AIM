using Godot;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Game.Bots;
using CaValAim.Maps;
using CaValAim.UI;

namespace CaValAim.Modes;

/// <summary>Accumulates body exposure during angle clearing, separating one threat from overlapping angles.</summary>
public sealed class AngleExposureTracker
{
    public float Seconds { get; private set; }
    public float OverlapSeconds { get; private set; }
    public int MaxSimultaneous { get; private set; }

    public void Add(int visibleThreats, float dt)
    {
        if (visibleThreats <= 0 || dt <= 0) return;
        Seconds += dt;
        if (visibleThreats > 1) OverlapSeconds += dt;
        MaxSimultaneous = Math.Max(MaxSimultaneous, visibleThreats);
    }
}

/// <summary>Slice the pie on a real map: clear every defender while keeping overlapping exposure to a minimum.</summary>
public sealed class AngleClearMode : MapMode
{
    public override string Key => "angleclear";
    public override string Name => "Angle Clear";
    public override string Description => "Clear a real site one angle at a time. Track how often two or more defenders can see you.";
    public override string SimKind => "bot";
    public override AimFocus? Focus => between > 0 ? null : NearestHead(defenders.Select(d => d.Body));
    public override IEnumerable<Vector3> GuideTargets => between > 0 ? Array.Empty<Vector3>()
        : defenders.Where(d => GodotObject.IsInstanceValid(d.Body) && !d.Body.Dead).Select(d => d.Body.Feet);

    readonly List<(BotCharacter Body, BotBrain Brain)> defenders = new();
    readonly AngleExposureTracker exposure = new();
    readonly List<float> clearTimes = new();
    float roundStart, between, overlapPenalty;
    int won, lost;

    protected override void Setup() => NewRound();

    void NewRound()
    {
        foreach (var d in defenders) G.Despawn(d.Body);
        defenders.Clear();
        var startEye = SpawnFeet + new Vector3(0, PlayerView.EyeHeight, 0);
        var exposed = new[]
        {
            startEye, startEye + Vector3.Down * 0.45f,
            startEye + new Vector3(0.35f, -0.3f, 0), startEye + new Vector3(-0.35f, -0.3f, 0),
            startEye + new Vector3(0, -0.3f, 0.35f), startEye + new Vector3(0, -0.3f, -0.35f),
        };
        int count = Tier <= 1 ? 3 : 4;
        var pool = MapSpot.Enemies.Where(e => exposed.All(p => !MapSpot.LineOfSight(EyeOf(e), p))).OrderBy(_ => Rng.Next()).Take(count);
        foreach (var spot in pool) defenders.Add(SpawnDefender(spot, MapSpot.Choke + new Vector3(0, 1.5f, 0)));
        roundStart = Now;
        G.Respawn(SpawnFeet, MapSpot.StartYaw);
        G.Mover.ResetStops();
    }

    public override void Update(float dt)
    {
        if (between > 0)
        {
            between -= dt;
            if (between <= 0) NewRound();
            return;
        }
        foreach (var d in defenders) { d.Brain.Update(G, dt); TrackSeen(d.Body); }
        if (between > 0) return;
        int visible = defenders.Count(d => !d.Body.Dead && d.Brain.SeesPlayer);
        exposure.Add(visible, dt);
        if (visible > 1)
        {
            overlapPenalty += dt * (visible - 1) * 4f;
            int penalty = (int)overlapPenalty;
            if (penalty > 0) { Score -= penalty; overlapPenalty -= penalty; }
        }
        if (defenders.Count > 0 && defenders.All(d => d.Body.Dead))
        {
            float t = Now - roundStart;
            clearTimes.Add(t);
            won++;
            Event("round_won", t);
            Score += 200 + (int)Mathf.Max(0, (20 - t) * 15);
            G.Banner(Loc.Spanish ? $"ÁNGULOS LIMPIOS  {t:0.0}s" : $"ANGLES CLEAR  {t:0.0}s", UiTheme.Good);
            between = 1.5f;
        }
        else if (Now - roundStart > Difficulty.SiteRoundTime(Tier))
        {
            lost++;
            Event("round_lost");
            G.Banner("TIME", UiTheme.Warn);
            between = 1.5f;
        }
    }

    public override void OnPlayerDied()
    {
        lost++; Deaths++; Score -= 100;
        Event("round_lost");
        G.Banner(Loc.Spanish ? "HAS MUERTO" : "YOU DIED", UiTheme.Accent);
        between = 1.5f;
    }

    public override float OnBullet(Vector3 o, Vector3 d, bool accurate)
    {
        CountShot(accurate);
        if (between > 0) return float.PositiveInfinity;
        var hit = ShootBots(defenders.Select(x => x.Body), o, d, out var zone, out bool killed, out float dist, Wall(o, d));
        if (hit == null) return float.PositiveInfinity;
        Score += zone == HitZone.Head ? 50 : 15;
        if (killed) Score += 100;
        return dist;
    }

    public override string? Prompt => between > 0 ? null : defenders.Count(d => !d.Body.Dead && d.Brain.SeesPlayer) > 1
        ? (Loc.Spanish ? "Te ven varios ángulos: vuelve a cubierta y limpia uno cada vez" : "Multiple angles see you: back off and clear one at a time")
        : null;

    public override IEnumerable<(string Label, string Value)> ResultLines()
    {
        bool es = Loc.Spanish;
        yield return (es ? "Mapa" : "Map", $"{MapSpot.Map} {MapSpot.Name}");
        yield return (es ? "Rondas ganadas / perdidas" : "Rounds won / lost", $"{won} / {lost}");
        if (clearTimes.Count > 0) yield return (es ? "Tiempo medio de limpieza" : "Avg clear time", $"{clearTimes.Average():0.0} s");
        yield return (es ? "Máximo de ángulos viéndote a la vez" : "Max angles seeing you at once", exposure.MaxSimultaneous.ToString());
        yield return (es ? "Tiempo expuesto / con solapamiento" : "Exposure / overlapping exposure",
            $"{exposure.Seconds:0.0} s / {exposure.OverlapSeconds:0.0} s");
        if (Hits > 0) yield return (es ? "Precisión a la cabeza" : "Headshot %", $"{100f * HeadHits / Hits:0}%");
        foreach (var l in MovementLines()) yield return l;
    }

    public override int Badge() => won + lost == 0 ? -1 : Difficulty.BadgeWinRate(Tier, (float)won / (won + lost), 0.40f);
}
