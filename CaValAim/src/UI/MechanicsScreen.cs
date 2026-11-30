using CaValAim.Core;

namespace CaValAim.UI;

/// <summary>VALORANT mechanics curriculum: the same credited lessons and live drills, focused on execution.</summary>
public partial class MechanicsScreen : AcademyScreen
{
    internal static readonly string[] LessonIds = { "stop", "peek", "placement", "spray", "reaction" };

    public MechanicsScreen() : base(null, null, Academy.All.Where(t => LessonIds.Contains(t.Id))) { }

    protected override string PageTitle => L("MECÁNICAS", "MECHANICS");
    protected override string PageSubtitle => L(
        "COUNTER-STRAFE, PEEKS, LIMPIEZA DE ÁNGULOS, DISPARO Y REACCIÓN CON EJERCICIOS MEDIBLES",
        "COUNTER-STRAFE, PEEKS, ANGLE CLEARING, FIRING AND REACTION WITH MEASURABLE DRILLS");
}
