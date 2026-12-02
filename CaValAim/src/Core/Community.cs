using Godot;

namespace CaValAim.Core;

/// <summary>
/// Fixed community, source and donation pages plus the project contact action. Every browser address is compiled in
/// and checked against this allowlist: screens never open a URL that came from a file or the network.
/// </summary>
public static class CommunityLinks
{
    public const string VoltaicDiscord = "https://discord.gg/voltaic";
    public const string VoltaicSite = "https://voltaic.gg/";
    public const string VoltaicTwitter = "https://twitter.com/voltaicaim";
    public const string VoltaicPatreon = "https://www.patreon.com/voltaicaim";
    public const string VoltaicSini = "https://twitter.com/sinizap";
    public const string AimJourney = "https://docs.google.com/document/d/1JoNtoHK9GgJCjE-7yQxKXkpAkGJyOBBipiZqPNYwECs/edit";
    public const string AimGlossary = "https://docs.google.com/document/d/1evzPXTABYsNg3udHhl12ZkfBogscKhsEdF7AONjZPso/edit";
    public const string AimlabsRoutines = "https://docs.google.com/document/d/1G57JXXqyrF8Tz_keWhgPDeCwSp-dcjHmlVBUFWgskHs/edit";
    public const string KvKsRoutines = "https://docs.google.com/document/d/1TpFHOg6WbPS2iFie2z53AnyQTXQ_ZBg7lKNqjvWhXIE/edit";
    public const string CartoonGuide = "https://docs.google.com/document/d/1EXOctwlIy1-JwTH-diMplmQwlUv2zbUoIisr63GliQg/edit";
    public const string CartoonTwitch = "https://www.twitch.tv/cartoon";
    public const string CartoonTwitter = "https://twitter.com/cartoonFPS";
    public const string CartoonYouTube = "https://www.youtube.com/c/cartoonfps";
    public const string Minigodwarmup = "https://docs.google.com/document/d/1XGqfG1JQXqzuRNR7AGAXI7nxIbrm81BXS03zG1RTbIw/edit";
    public const string Minigod = "https://twitter.com/minigodcs";
    public const string VoltaicFundamentals = "https://voltaic.gg/resources/valorant-fundamentals";
    public const string VoltaicRamp = "https://voltaic.gg/resources/valorant-ramp-kovaaks";
    public const string MotorVariability = "https://pmc.ncbi.nlm.nih.gov/articles/PMC11212619/";
    public const string PrePerformance = "https://www.tandfonline.com/doi/full/10.1080/1750984X.2021.1944271";
    public const string PayPalDonate = "https://www.paypal.com/ncp/payment/8MEU93SCEPAGN";
    public const string ValTrainerSource = "https://github.com/idoraz1/ValTrainer";
    public const string ProjectSource = "https://github.com/Pyromesis/CA-VAL-AIM";
    public const string ContactEmail = "ca.next.project@gmail.com";

    static readonly HashSet<string> Allowed = new(StringComparer.Ordinal)
    {
        VoltaicDiscord, VoltaicSite, VoltaicTwitter, VoltaicPatreon, VoltaicSini, AimJourney, AimGlossary,
        AimlabsRoutines, KvKsRoutines, CartoonGuide, CartoonTwitch, CartoonTwitter, CartoonYouTube,
        Minigodwarmup, Minigod, VoltaicFundamentals, VoltaicRamp, MotorVariability, PrePerformance, PayPalDonate,
        ValTrainerSource, ProjectSource,
    };

    public static bool OpenContact()
    {
        string subject = Uri.EscapeDataString(Loc.Spanish ? "CA-VAL-AIM: bug o sugerencia" : "CA-VAL-AIM bug report or suggestion");
        string body = Uri.EscapeDataString(Loc.Spanish
            ? "Describe aquí el bug o la sugerencia. No incluyas contraseñas ni claves API."
            : "Describe the bug or suggestion here. Do not include passwords or API keys.");
        try { return OS.ShellOpen($"mailto:{ContactEmail}?subject={subject}&body={body}") == Error.Ok; }
        catch (Exception e) { Log.Error($"Couldn't open the contact email: {e.Message}"); return false; }
    }

    /// <summary>Opens one of the known community pages; returns false for anything else (and never throws).</summary>
    public static bool Open(string? url)
    {
        if (url == null || !Allowed.Contains(url)) return false;
        try { return OS.ShellOpen(url) == Error.Ok; }
        catch (Exception e) { Log.Error($"Couldn't open {url}: {e.Message}"); return false; }
    }

    /// <summary>Human-readable host for the "source" lines, e.g. "docs.google.com".</summary>
    public static string Host(string url)
    {
        try { return new Uri(url).Host; } catch { return url; }
    }
}
