namespace CaValAim.Modes;

public static class ModeRegistry
{
    // The 60-drill aim set (15 flicking, 15 tracking, 15 micro-adjustment, 15 reflex: Modes/AimVariants.cs), after the rest.
    static ModeRegistry() { All.AddRange(AimVariants.Factories()); All.AddRange(ReactionGameMode.Factories()); }

    public static readonly List<Func<TrainingMode>> All = new()
    {
        () => new GridshotMode(),
        () => new FlickMode(),
        () => new SpidershotMode(),
        () => new TrackingMode(),
        () => new StrafeBotsMode(),
        () => new PeekMode(),
        () => new OperatorMode(),
        () => new SprayControlMode(Core.WeaponKind.Vandal),
        () => new SprayControlMode(Core.WeaponKind.Phantom),
        () => new SprayTransferMode(),
        () => new CounterStrafeMode(),
        () => new PeekDuelMode(),
        () => new PeekDuelMode("close"),
        () => new PeekDuelMode("long"),
        () => new SiteClearMode(),
        () => new AngleClearMode(),
        () => new FlashDodgeMode(),
        () => new ReactionMode(),
        () => new SensFinderMode(),
        () => new CrosshairFinderMode(),
        () => DeathmatchMode.FromSettings(),
        // v1.4.0
        () => new MicroshotMode(),
        () => new TargetSwitchMode(),
        () => new PopupMode(),
        () => new LongTapsMode(),
        () => new JumpPeekMode(),
        () => new JigglePeekMode(),
        () => new PeekMixMode(),
        () => new PostPlantMode(),
        () => new RetakeMode(),
        () => new AnchorMode(),
        () => new SoundLockMode(),
        () => new FlashPeekMode(),
        () => new ReconMode(),
        () => new SmokeExecuteMode(),
        () => new MobilityEntryMode(),
        () => new ChamberMode(),
        // v1.18.0
        () => new ArsenalMode(),
        () => new AirTrackingMode(),
        () => new ReactiveTrackingMode(),
        // v2.5.0: the movement drill behind the Anti-Mirroring glossary entry and the MIRRORING coach diagnosis.
        () => new AntiMirrorMode(),
        () => new ReactionLabMode(ReactionCategory.Visual),
        () => new ReactionLabMode(ReactionCategory.Audio),
        () => new ReactionLabMode(ReactionCategory.Peripheral),
        () => new ReactionLabMode(ReactionCategory.Choice),
        () => new ReactionLabMode(ReactionCategory.Flick),
    };

    /// <summary>
    /// Drills that take an argument after a colon, usually an agent ("flashpeek:skye", "smokeexec:omen", "anchor:killjoy"):
    /// base key to factory(argument). An instance's <see cref="TrainingMode.Key"/> includes its argument, so stats, telemetry
    /// and personal bests are kept per agent. Each drill falls back to its default for arguments it doesn't support.
    /// </summary>
    public static readonly Dictionary<string, Func<string, TrainingMode>> WithArg = new(StringComparer.OrdinalIgnoreCase)
    {
        ["flashpeek"] = a => new FlashPeekMode(a),
        ["recon"] = a => new ReconMode(a),
        ["smokeexec"] = a => new SmokeExecuteMode(a),
        ["mobility"] = a => new MobilityEntryMode(a),
        ["chamber"] = a => new ChamberMode(a),
        ["anchor"] = a => new AnchorMode(a),
        [ReactionStats.Base] = a => new ReactionLabMode(a),
        ["reactgame"] = a => ReactionGameMode.Parse(a) ?? new ReactionGameMode(ReactionGameKind.Flash, 0),
        ["flickx"] = a => AimVariants.Make("flickx", a),
        ["trackv"] = a => AimVariants.Make("trackv", a),
        ["microx"] = a => AimVariants.Make("microx", a),
        ["reflex"] = a => AimVariants.Make("reflex", a),
    };

    /// <summary>Factory for a mode key: "flick", or "base:argument" for drills in <see cref="WithArg"/> ("flashpeek" alone = default argument).</summary>
    public static Func<TrainingMode>? Find(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        int c = key.IndexOf(':');
        if (c > 0 && WithArg.TryGetValue(key[..c], out var make)) { string arg = key[(c + 1)..]; return () => make(arg); }
        var plain = All.FirstOrDefault(f => f().Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (plain != null) return plain;
        return WithArg.TryGetValue(key, out var def) ? () => def("") : null;
    }
}
