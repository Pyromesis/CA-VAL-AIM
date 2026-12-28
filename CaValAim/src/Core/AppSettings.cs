using System.Text.Json;
using System.Text.Json.Serialization;

namespace CaValAim.Core;

/// <summary>Trainer-side preferences. Anything set to -1 / false falls back to the imported Valorant value.</summary>
public sealed class AppSettings
{
    public string? AccountId;          // null = Valorant's last used account
    public bool UseSensOverride;
    public float SensOverride = 0.4f;
    public float ValorantSens;         // last sensitivity imported from VALORANT (0 = none yet): lets a CUSTOM copy follow it
    public int Dpi = 800;              // measures physical sensitivity and preserves it when category profiles use another DPI
    public Dictionary<string, CategorySensitivity> CategorySensitivities = new();
    public bool LiveSensitivityEnabled;
    public Dictionary<string, SensitivitySearchValue> LiveSensitivityValues = new();
    public int EnemyColorOverride = -1;
    public string EnemyColorCustom = ""; // "#RRGGBB", used when EnemyColorOverride == 4 (custom colour picker)
    public string WallColorCustom = "";  // "#RRGGBB" wall tint multiplier for blockout + real art ("" = theme colours)
    public string FloorColorCustom = ""; // "#RRGGBB" floor tint multiplier ("" = theme colours)
    public int MapMood;                  // 0 map default, 1 day, 2 dusk, 3 night (WorldLighting.ApplyMood)
    public int WindowModeOverride = -1;
    public int MonitorOverride = -1;   // -1 = same monitor as Valorant
    public int VSyncOverride = -1;     // -1 Valorant, 0 off, 1 on
    public int FpsCapOverride = -1;    // -1 Valorant, 0 unlimited, else cap
    public bool ShowFps;               // on-screen FPS + frame time (ms) during drills; VALORANT's own counter also works on its own
    public int Difficulty = 1;         // legacy (raylib build): 0 easy, 1 normal, 2 hard
    public int Tier = 1;               // skill tier 0..4 (rank-calibrated), see Difficulty.cs
    public int Quality = 1;            // graphics preset: 0 Low (≈300 FPS), 1 Medium (≈150), 2 High (≈85), 3 Ultra (≈60) on a GTX 1050-class GPU
    public float ViewmodelFov = 70f;
    public string MapKey = "random";   // map for map-based drills
    public string Language = "en";     // UI language: "en" or "es"
    public bool OnboardingCompleted;   // first-run language/game/configuration wizard (existing settings never see it)
    public string TrainingGame = "valorant"; // training intent: valorant, cs2, apex, overwatch2, fortnite, cod, rainbow6, other
    public bool UseValorantConfig = true; // false = standard app defaults; VALORANT files are always read-only
    public int PrimaryRifle;           // rifle drills: 0 = Vandal, 1 = Phantom
    public bool ValorantWeapons = true; // false = weaponless trainer gun in every drill (no model, bullets 100% on the crosshair; see Weapons.Trainer)
    public int WeaponOverride = -1;    // every drill with any weapon: -1 = the drill's own, else an index into Weapons.AllPlayable
    public bool ProgressiveDifficulty; // after each scored run, move the tier up on a strong run and down on a poor one
    public int AmmoMode = -1;          // -1 = the drill's default, 0 = real magazines/reserve, 1 = infinite
    public int DmDifficulty = 1;       // Deathmatch bots: 0 Easy, 1 Medium, 2 Hard, 3 Nightmare (DeathmatchRules)
    public int DmPlayers = 12;         // Deathmatch lobby size including you (4..12)
    public float DmMinutes = 9f;       // Deathmatch length in minutes (VALORANT: 9; first to 40 kills)
    public bool LiveCoach = true;      // the coach's cues during a run (Analysis/LiveCoach)
    public bool AiCoachEnabled;        // optional post-run and aggregate Coach analysis (off by default)
    public string AiProvider = "nvidia"; // nvidia, openai, grok, anthropic, gemini or local
    public string? AiModelOverride;    // optional advanced override; empty uses the reviewed provider default
    public string LocalModelTier = "light"; // light, medium or large; downloads are always explicit
    public Dictionary<string, string> AiApiKeysProtected = new(); // per-provider DPAPI ciphertexts, never plaintext
    public string? AiApiKeyProtected;  // legacy NVIDIA ciphertext, retained for migration and compatibility
    public bool UnscoredWarmup;
    public int GuideLine = 0;          // guide to the nearest target: 0 = off, 1 = aim line, 2 = aim line + route on map drills (GuideSession)
    public float Volume = 0.5f;
    public bool SoftGameAudio = true;
    public float ShotVolume = 0.75f;
    public float FeedbackVolume = 0.85f;
    public bool UiSounds = true;       // interface sounds (menu clicks, confirmations); hover is always silent (1.18)
    public float UiVolume = 0.35f;     // interface sounds' volume, relative to Volume
    public bool Outlines = true;      // enemy outline + fresnel (Valorant: "Hide outlines and fresnel" off)
    public string TargetStyle = "valorant"; // aim-drill targets: "valorant" = dark body + enemy-colour outline/fresnel, "classic" = solid enemy-colour sphere
    public bool ViewModel = true;      // first-person gun
    public bool RecoilEnabled = true;  // pause menu: camera climb from the weapon pattern (spread still applies)
    public bool LeftHandedWeapon;      // weapon hand: false = right (default), true = left (VALORANT's own setting is not used)
    public bool UseFinderCrosshair;    // crosshair: false = VALORANT's (imported), true = FinderCrosshairCode
    public string? FinderCrosshairCode; // VALORANT profile code from the Crosshair Finder ("Use in CA-VAL-AIM") or pasted (Settings → Crosshair); VALORANT itself is never changed
    public string? FinderCrosshairTab;  // "primary" / "ads" / "sniper": only that tab of FinderCrosshairCode is used, on top of the live VALORANT import (Crosshair Finder); null = the whole code (a pasted code, results from before 1.6)
    public string? LastFinderCrosshairCode; // the latest Crosshair Finder result, kept so it can be copied any time (Settings → Crosshair)

    // ---- updates / version (see UpdateCheck, WhatsNew, UpdatesPrompt) ----
    public bool? UpdatesConsent;       // null = automatic updates were never turned off, true = enabled, false = the player turned them off
    public bool CheckUpdates = true;   // ask GitHub for a newer release (at startup and every 6 h, see UpdateCheck)
    public bool AutoDownloadUpdates = true; // download a newer release in the background and install it on restart (see Updater)
    public long LastUpdateCheck;       // unix seconds (UTC) of the last check that got an answer from GitHub
    public string? LatestVersion;      // newest release that check found ("1.2.0"), null = none / never checked
    public string? LatestUrl;          // its release page
    public UpdateAssets? LatestAssets; // its downloads (installer, portable zip, SHA256SUMS.txt)
    public string? SkippedVersion;     // "Skip this version" on the menu's update banner
    public string? LastSeenVersion;    // version whose "What's new" was shown (or that was installed fresh)

    static readonly JsonSerializerOptions Json = new() { IncludeFields = true, WriteIndented = true };
    static string FilePath => Path.Combine(Paths.DataDir, "settings.json");

    /// <summary>True when no settings file was loaded (first run, or the file was unreadable): first-run defaults apply.</summary>
    [JsonIgnore] public bool IsNew;
    /// <summary>Why the graphics quality was picked automatically on this first run (null = the user's saved choice).</summary>
    [JsonIgnore] public string? AutoQualityReason;

    /// <summary>Automatic update checks and background downloads are on unless the player turned them off in
    /// Settings → About (existing settings that answered "not now" keep UpdatesConsent = false).</summary>
    [JsonIgnore] public bool AutoUpdates => UpdatesConsent != false && CheckUpdates;

    /// <summary>settings.json exists but couldn't be opened (locked, no permission, OneDrive placeholder offline):
    /// run with defaults but never overwrite the user's file this session.</summary>
    [JsonIgnore] bool readFailed;

    public static AppSettings Load()
    {
        string path = FilePath;
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings { IsNew = true };
        }
        catch (Exception e) when (Paths.IsCorruptData(e)) { Paths.KeepCorrupt(path, e); /* start fresh */ }
        catch (Exception e)
        {
            Log.Error($"{path} couldn't be opened ({e.Message}); using defaults and leaving the file alone");
            return new AppSettings { IsNew = true, readFailed = true };
        }
        return new AppSettings { IsNew = true };
    }

    /// <summary>Set for --dev runs: changes stay in memory and never reach the user's settings file.</summary>
    public static bool ReadOnly;

    /// <summary>Never throws: an unwritable data folder is logged and reported via <see cref="Paths.LastWriteError"/>.</summary>
    public void Save()
    {
        if (ReadOnly || readFailed) return;
        try
        {
            if (Paths.TryWriteAllText(FilePath, JsonSerializer.Serialize(this, Json)))
                SensitivityHistory.RecordConfiguration(this);
        }
        catch (Exception e) { Log.Error($"Saving settings failed: {e.Message}"); }
    }
}
