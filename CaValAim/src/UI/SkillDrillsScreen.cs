using System.Globalization;
using Godot;
using CaValAim.Analysis;
using CaValAim.Core;
using CaValAim.Modes;

namespace CaValAim.UI;

/// <summary>
/// Only the exercises that train one coach skill (opening a skill row in the profile): the coach's curated
/// drills for it first, then every library drill in the matching sections. In aim-only mode ("other games")
/// the list is additionally restricted to generic aim drills without movement.
/// </summary>
public partial class SkillDrillsScreen : ScreenBase
{
    readonly Skill skill;

    public SkillDrillsScreen(Skill skill) => this.skill = skill;

    protected override bool AnimatedBackdrop => false;

    protected override void Back() => Main.I.ShowProfile();

    static string L(string en, string es) => Loc.Spanish ? es : en;

    /// <summary>Does this drill train the skill? By library section for the generic aim skills, by key family
    /// for the tactical ones (peek/placement, spray, movement and agent utility drills share one section).</summary>
    internal static bool Matches(Skill s, TrainingMode m)
    {
        string sec = TrainingCatalog.SectionOf(m);
        string key = m.Key;
        string b = key.Split(':')[0];
        return s switch
        {
            Skill.Flicking => sec == "Precision",
            Skill.Precision => sec is "Micro" or "Precision",
            Skill.Tracking => sec is "Tracking" or "Reactive" or "Control",
            Skill.Reaction => sec is "Reflex" or "ReactionGames" || b == "reactionlab" || b == "reactlab" || key == "reaction",
            Skill.CrosshairPlacement => b is "peek" or "peekduel" or "peek_mix" or "siteclear" or "angleclear" or "jigglepeek" or "jumppeek",
            Skill.SprayControl => b.StartsWith("spray", StringComparison.Ordinal),
            Skill.Movement => b is "counterstrafe" or "jumppeek" or "mobility" or "anti-mirror" or "peekduel",
            Skill.Utility => b is "flashpeek" or "recon" or "smokeexec" or "chamber" or "anchor" or "flashmap" or "flashdodge" or "sound",
            _ => false,
        };
    }

    /// <summary>Curated drills first (best first), then the rest of the matching library; aim-only mode keeps
    /// only generic aim drills.</summary>
    internal static List<(Func<TrainingMode> Make, TrainingMode Info)> DrillsFor(Skill s, bool aimOnly)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(Func<TrainingMode>, TrainingMode)>();
        void Add(Func<TrainingMode> make, TrainingMode info)
        {
            if (aimOnly && !TrainingCatalog.IsAimOnly(info)) return;
            if (seen.Add(info.Key)) list.Add((make, info));
        }
        foreach (string key in CoachPlan.DrillsFor(s))
            if (ModeRegistry.Find(key) is { } make) Add(make, make());
        var rest = ModeRegistry.All
            .Select(f => (Make: f, Info: f()))
            .Where(x => Matches(s, x.Info))
            .OrderBy(x => TrainingCatalog.SectionOf(x.Info), StringComparer.Ordinal)
            .ThenBy(x => Loc.T(x.Info.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var x in rest) Add(x.Make, x.Info);
        return list;
    }

    protected override void Build()
    {
        float k = K;
        var vp = GetViewportRect().Size;
        float side = Mathf.Clamp(vp.X * 0.05f, 28 * k, 112 * k);
        AddChild(new MinimalBackdrop());
        var page = Margins(VBox(0), side, 44 * k, side, 30 * k);
        page.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(page);
        var col = (VBoxContainer)page.GetChild(0);

        var head = HBox(0);
        var back = new MLink { K = k, Label = L("← AIM COACH", "← ENTRENADOR"), Px = 12.5f, Delay = 0.02f };
        back.Pressed += Main.I.ShowProfile;
        head.AddChild(back);
        head.AddChild(Expander());
        var menu = new MLink { K = k, Label = "MENU", Px = 12.5f, Delay = 0.05f };
        menu.Pressed += Main.I.ShowMenu;
        head.AddChild(menu);
        col.AddChild(head);
        col.AddChild(Spacer(0, 40 * k));

        var drills = DrillsFor(skill, Main.I.AimOnly);
        col.AddChild(new MText { K = k, Text = L("AIM COACH · SKILL DRILLS", "ENTRENADOR · EJERCICIOS DE LA HABILIDAD"), Font = UiTheme.HudWide, Px = 11.5f, Color = UiTheme.Faint, Delay = 0.08f });
        col.AddChild(Spacer(0, 6 * k));
        col.AddChild(new MText { K = k, Text = CoachSkills.Name(skill), Font = UiTheme.Light, Px = 56, Delay = 0.12f });
        col.AddChild(Spacer(0, 6 * k));
        col.AddChild(new MText
        {
            K = k, Font = UiTheme.Body, Px = 15, Color = UiTheme.Dim, Delay = 0.16f,
            Text = drills.Count == 0
                ? L("No generic aim drills train this skill — it belongs to VALORANT execution. Switch the menu game back to VALORANT to play them.",
                    "Ningún ejercicio genérico de aim entrena esta habilidad: es propia de la ejecución en VALORANT. Vuelve a poner el juego en VALORANT en el menú para jugarlos.")
                : $"{CoachSkills.About(skill)} {drills.Count} {L("drills", "ejercicios")}.",
        });
        col.AddChild(Spacer(0, 30 * k));
        col.AddChild(new MRule { Delay = 0.2f });

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        col.AddChild(scroll);
        var body = VBox(0);
        body.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(body);

        var bests = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in Main.I.Stats.Runs)
            if (r.Tier == Main.I.Tier && (!bests.TryGetValue(r.Mode, out int b) || r.Score > b)) bests[r.Mode] = r.Score;

        int i = 0;
        foreach (var (make, info) in drills)
        {
            var m = make;
            string section = TrainingCatalog.SectionName(TrainingCatalog.SectionOf(info));
            int pb = bests.TryGetValue(info.Key, out int best) ? best : -1;
            var row = new MDrillRow
            {
                K = k, Title = Loc.T(info.Name),
                Meta = $"{section}  ·  {Loc.T(info.Description)}",
                Value = pb >= 0 ? pb.ToString("#,0", CultureInfo.InvariantCulture) : "",
                ValueCaption = pb >= 0 ? L("BEST", "RÉCORD") : "",
                FavoriteType = FavoriteKind.Drill, FavoriteKey = info.Key,
                Delay = 0.22f + Math.Min(0.42f, i++ * Mn.Stagger * 0.4f),
                CustomMinimumSize = new Vector2(0, 62 * k), SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TooltipText = L("Click to preview, then START to play", "Clic para ver la vista previa y luego EMPEZAR"),
            };
            row.Pressed += () => DrillPreview.Open(this, K, m, () => Main.I.StartMode(m), freePlay: () => Main.I.StartMode(m, true));
            body.AddChild(row);
        }
        if (drills.Count == 0)
            body.AddChild(new MText
            {
                K = k, Font = UiTheme.Body, Px = 15, Color = UiTheme.Dim, Delay = 0.24f,
                Text = L("Switch the game in the main menu back to VALORANT to see this skill's drills.",
                         "Vuelve a poner el juego en VALORANT en el menú principal para ver los ejercicios de esta habilidad."),
            });
    }
}
