using Godot;

namespace CaValAim.Audio;

/// <summary>
/// Bundled audio uses original synthesis and CC0 recordings. Recipes approximate VALORANT's
/// sound design (punchy Vandal crack, "metal bat" headshot, rising multi-kill sounds, footsteps, a distinct
/// cue per agent flash). 2D sounds use a pool of AudioStreamPlayers; world sounds use AudioStreamPlayer3D
/// (engine panning from the camera) with a VALORANT-like flat distance curve.
/// </summary>
public partial class Sfx : Node
{
    const float SR = 44100f;
    public static Sfx I { get; private set; } = null!;
    public static float Volume = 0.5f;

    readonly Dictionary<string, AudioStream> streams = new();
    /// <summary>Recorded CC0 variants (gunshots, reloads, footsteps) — preferred over the synthesized sound of the same name.</summary>
    readonly Dictionary<string, AudioStream[]> recorded = new();
    readonly List<AudioStreamPlayer> players2D = new();
    readonly List<AudioStreamPlayer3D> players3D = new();
    readonly List<AudioStreamPlayer> cues2D = new();
    readonly List<AudioStreamPlayer3D> cues3D = new();
    int next2D, next3D;
    ulong nextMissCue;
    static bool Gunshot(string name) => name is "vandal" or "phantom" or "operator" or "sheriff" or "enemyshot";
    static bool Feedback(string name) => name is "head" or "body" or "fail" or "miss" or "track_contact"
        or "kill1" or "kill2" or "kill3" or "kill4" or "kill5";
    internal static bool IsAbilityCue(string name) => name.StartsWith("phoenix_") || name.StartsWith("breach_") ||
        name.StartsWith("kayo_") || name.StartsWith("skye_") || name.StartsWith("yoru_") || name.StartsWith("vyse_") || name.StartsWith("dizzy_") || name == "flash_ring";
    readonly Dictionary<AudioStreamPlayer3D, (float Range, float Floor, float Gain)> spatial = new();

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera) return;
        foreach (var (player, settings) in spatial)
        {
            if (!player.Playing) continue;
            float distance = player.GlobalPosition.DistanceTo(camera.GlobalPosition);
            player.VolumeDb = Mathf.LinearToDb(Mathf.Max(1e-6f,
                Volume * settings.Gain * DistanceGain(distance, settings.Range, settings.Floor)));
        }
    }

    internal static float DistanceGain(float distance, float range, float floor)
    {
        if (range <= 0 || distance >= range) return 0;
        float k = Mathf.Clamp((distance - 2f) / MathF.Max(0.001f, range - 2f), 0f, 1f);
        floor = Mathf.Clamp(floor, 0f, 1f);
        return (floor + (1 - floor) * (1 - k) * (1 - k)) * (k < 0.9f ? 1f : (1 - k) / 0.1f);
    }

    public override void _Ready()
    {
        I = this;
        SetupGameBus();
        for (int i = 0; i < 24; i++) { var p = new AudioStreamPlayer { Bus = "Game" }; AddChild(p); players2D.Add(p); }
        for (int i = 0; i < 24; i++)
        {
            var p = new AudioStreamPlayer3D { Bus = "Game", AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, MaxDistance = 0, PanningStrength = 0.85f };
            AddChild(p);
            players3D.Add(p);
        }
        for (int i = 0; i < 8; i++) { var p = new AudioStreamPlayer { Bus = "Game" }; AddChild(p); cues2D.Add(p); }
        for (int i = 0; i < 12; i++)
        {
            var p = new AudioStreamPlayer3D { Bus = "Game", AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, MaxDistance = 0, PanningStrength = 1f };
            AddChild(p); cues3D.Add(p);
        }
        LoadRecorded();
        Build();
    }

    /// <summary>Every game sound goes through one "Game" bus: a gentle compressor glues overlapping shots and
    /// feedback together and a limiter ceiling keeps the summed peaks under 0 dBFS instead of clipping harshly
    /// when a spray, a headshot ding and an enemy shot land in the same frame. Synthesis peaks are already
    /// normalised; this only tames sums. UI clicks ride the same bus at low level and are unaffected in practice.</summary>
    static void SetupGameBus()
    {
        if (AudioServer.GetBusIndex("Game") >= 0) return;
        int idx = AudioServer.BusCount;
        AudioServer.AddBus();
        AudioServer.SetBusName(idx, "Game");
        AudioServer.SetBusSend(idx, "Master");
        AudioServer.AddBusEffect(idx, new AudioEffectCompressor
        {
            Threshold = -16f, Ratio = 3f, AttackUs = 800f, ReleaseMs = 120f, Mix = 0.85f,
        });
        AudioServer.AddBusEffect(idx, new AudioEffectHardLimiter
        {
            CeilingDb = -1.5f,
        });
        if (Core.CmdLine.Dev) GD.Print("[audio] Game bus ready: compressor (-16 dB, 3:1) + hard limiter (ceiling -1.5 dB)");
    }

    /// <summary>CC0 recordings and separately attributed original flash events. See CREDITS.md.</summary>
    void LoadRecorded()
    {
        void Rec(string name, params string[] files)
        {
            var list = files.Select(f => ResourceLoader.Exists(f) ? GD.Load<AudioStream>(f) : null).Where(x => x != null).Cast<AudioStream>().ToArray();
            if (list.Length > 0) recorded[name] = list;
        }
        const string W = "res://assets/audio/weapons/";
        Rec("vandal", W + "rifle_ak_shot_01.wav", W + "rifle_ak_shot_02.wav", W + "rifle_ak_shot_03.wav");
        Rec("phantom", W + "rifle_ar_shot_01.wav", W + "rifle_ar_shot_02.wav");
        Rec("operator", W + "sniper_bolt_shot_01.wav", W + "sniper_bolt_shot_02.wav");
        Rec("sheriff", W + "pistol_shot_01.wav", W + "pistol_shot_02.wav", W + "pistol_shot_03.wav");
        Rec("enemyshot", W + "rifle_ak_shot_01.wav", W + "rifle_ak_shot_02.wav", W + "rifle_ak_shot_03.wav");
        Rec("reload_rifle", W + "rifle_reload_airsoft.wav");
        Rec("reload_pistol", W + "pistol_reload.wav");
        const string F = "res://assets/audio/footsteps/";
        Rec("footstep", Enumerable.Range(0, 5).Select(i => $"{F}footstep_concrete_00{i}.ogg").ToArray());

        // Lotus stone door / rope ascender: CC0 impact recordings (mining = grinding rock, plate = button clunk,
        // bell = the door's stop, metal = the ascender's spool).
        const string IM = "res://assets/audio/impacts/";
        Rec("stone_turn", Enumerable.Range(0, 5).Select(i => $"{IM}impactMining_00{i}.ogg").ToArray());
        Rec("stone_start", Enumerable.Range(0, 5).Select(i => $"{IM}impactPlate_heavy_00{i}.ogg").ToArray());
        Rec("stone_stop", Enumerable.Range(0, 5).Select(i => $"{IM}impactBell_heavy_00{i}.ogg").ToArray());
        Rec("rope", IM + "impactMetal_light_002.ogg");

        // Original Wwise flash events take priority over the synthesized fallback cues.
        // <agent>_windup lasts exactly the windup and peaks at its end, so start it at (pop - windup).
        // The old synthesized "<agent>_wind", "flashpop" and "shatter" keys below in Build() stay as they were.
        const string FL = "res://assets/audio/flash/";
        foreach (var key in new[]
        {
            "phoenix_throw", "phoenix_flight", "phoenix_windup", "phoenix_pop",
            "breach_throw", "breach_flight", "breach_windup", "breach_pop",
            "kayo_throw", "kayo_flight", "kayo_windup", "kayo_windup_bounce", "kayo_pop",
            "skye_throw", "skye_flight", "skye_windup", "skye_pop",
            "yoru_throw", "yoru_flight", "yoru_windup", "yoru_pop",
            "vyse_throw", "vyse_flight", "vyse_windup", "vyse_pop",
            "dizzy_throw", "dizzy_form", "dizzy_active", "dizzy_spit", "dizzy_incoming", "dizzy_splat", "dizzy_down", "dizzy_bubble",
            "flash_ring", "skye_pop_nohit",
        })
        {
            Rec(key, FL + key + ".wav");
            var originals = Enumerable.Range(0, 3).Select(i => FL + "originals/" + key + (i == 0 ? "" : "_" + (i + 1)) + ".wav")
                .Where(f => ResourceLoader.Exists(f)).ToArray();
            if (originals.Length > 0)
            {
                Rec(key, originals);
                if (Core.CmdLine.Has("--dev")) Core.Log.Info($"[audio] Original flash cue: {key} ({originals.Length} variants)");
            }
            // Optional local files take priority without changing cue timing or world positioning.
            var local = Path.Combine(Core.Paths.DataDir, "audio", "flash", key + ".wav");
            if (!File.Exists(local)) continue;
            try
            {
                if (new FileInfo(local).Length is <= 44 or > 16 * 1024 * 1024)
                { Core.Log.Error($"Flash audio rejected (invalid size): {key}"); continue; }
                var clip = AudioStreamWav.LoadFromFile(local);
                if (clip == null || clip.GetLength() <= 0 || clip.GetLength() > 15)
                { Core.Log.Error($"Flash audio rejected (invalid or longer than 15 seconds): {key}"); continue; }
                clip.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
                recorded[key] = new AudioStream[] { clip };
                Core.Log.Info($"[audio] Local flash cue loaded: {key}");
            }
            catch (Exception e) { Core.Log.Error($"Flash audio could not load {key}: {e.Message}"); }
        }
    }

    /// <summary>Skye's success cue also applies to a target that turns away but remains in range and line of sight.</summary>
    public static string FlashPopCue(string slug, bool targetReached) =>
        slug == "skye" && !targetReached && I.recorded.ContainsKey("skye_pop_nohit") ? "skye_pop_nohit" : slug + "_pop";

    AudioStream? Pick(string name) =>
        (Gunshot(name) || Feedback(name)) && Main.I?.Settings?.SoftGameAudio != false &&
            streams.TryGetValue("soft_" + name, out var soft) ? soft
        : recorded.TryGetValue(name, out var r) ? r[Random.Shared.Next(r.Length)] : streams.TryGetValue(name, out var s) ? s : null;

    static float GameGain(string name)
    {
        var st = Main.I?.Settings;
        if (st == null) return 1;
        float gain = Gunshot(name) ? st.ShotVolume : Feedback(name) ? st.FeedbackVolume : 1f;
        return float.IsFinite(gain) ? Mathf.Clamp(gain, 0, 1) : 1f;
    }

    void Build()
    {
        var rng = new Random(7);
        float N() => (float)rng.NextDouble() * 2 - 1;

        void SoftShot(string key, float start, float end, float body, float filter)
        {
            Add("soft_" + key, .13f, 1, () =>
            {
                var wash = new BP(filter, .65f);
                var thump = new Sweep(start, end, .052f);
                return t => thump.Next(t) * Env(t, .0025f, body) * .34f
                    + wash.P(N()) * Env(t, .0018f, .012f) * .50f;
            });
        }
        SoftShot("vandal", 205, 113, .020f, 1200);
        SoftShot("phantom", 175, 100, .016f, 940);
        SoftShot("operator", 148, 66, .033f, 890);
        SoftShot("sheriff", 244, 138, .015f, 1450);
        SoftShot("enemyshot", 184, 105, .020f, 930);
        Add("soft_body", .085f, 1, () => t => (Sin(424, t) + .12f * Sin(848, t)) * Env(t, .004f, .016f) * .29f);
        Add("soft_head", .12f, 1, () => t => Sin(690, t) * Env(t, .004f, .022f) * .30f
            + Sin(920, t) * Env(t - .022f, .005f, .017f) * .12f);
        Func<float, float> SoftMiss() => t => (Sin(267, t) + .12f * Sin(534, t)) * Env(t, .004f, .014f) * .20f;
        Add("soft_fail", .07f, 1, SoftMiss);
        Add("miss", .07f, 1, SoftMiss);
        for (int i = 1; i <= 5; i++)
        {
            float frequency = 510 + 38 * i;
            Add("soft_kill" + i, .145f, 1, () => t => Sin(frequency, t) * Env(t, .004f, .028f) * .28f
                + Sin(frequency * 1.5f, t) * Env(t - .026f, .006f, .022f) * .13f);
        }

        // ---- Weapons ----
        Add("vandal", 0.35f, 6, () =>
        {
            var hp = new OnePole(2000); var bp = new BP(600, 0.8f); var clk = new BP(3500, 4); var tail = new OnePole(800);
            var sw = new Sweep(140, 55, 0.06f);
            return t => Sat(1.8f * (hp.HP(N()) * Env(t, 0.0005f, 0.012f) * 0.55f + bp.P(N()) * Env(t, 0.001f, 0.035f) * 0.45f
                + sw.Next(t) * Env(t, 0.0005f, 0.06f) * 0.6f + clk.P(N()) * Env(t, 0, 0.004f) * 0.2f
                + tail.LP(N()) * Env(t - 0.015f, 0.01f, 0.12f) * 0.15f)) * 0.7f;
        });
        Add("operator", 1.2f, 2, () =>
        {
            var hp = new OnePole(1000); var lp = new OnePole(400); var sw = new Sweep(80, 35, 0.1f);
            return t => Sat(1.8f * (sw.Next(t) * Env(t, 0.001f, 0.18f) * 0.9f + hp.HP(N()) * Env(t, 0.0005f, 0.025f) * 0.7f
                + lp.LP(N()) * (1 + 0.3f * Sin(7, t)) * Env(t, 0.01f, 0.4f) * 0.3f)) * 0.75f;
        });
        // Weaponless trainer gun (VALORANT weapons off): a short dry click-zap instead of a gunshot.
        Add("trainer", 0.08f, 4, () =>
        {
            var hp = new OnePole(3000);
            return t => Sat(1.2f * (hp.HP(N()) * Env(t, 0, 0.01f) * 0.5f + Sin(1800, t) * Env(t, 0, 0.02f) * 0.3f)) * 0.5f;
        });
        Add("bolt", 0.2f, 2, () =>
        {
            var a = new BP(2500, 3); var b = new BP(700, 2);
            return t => (a.P(N()) * Env(t, 0, 0.006f) * 0.5f + b.P(N()) * Env(t, 0, 0.015f) * 0.3f) * 1.4f;
        });
        Add("enemyshot", 0.35f, 4, () =>
        {
            var hp = new OnePole(1800); var bp = new BP(500, 0.8f); var sw = new Sweep(120, 50, 0.06f);
            return t => Sat(1.6f * (hp.HP(N()) * Env(t, 0.0005f, 0.015f) * 0.5f + bp.P(N()) * Env(t, 0.001f, 0.04f) * 0.4f
                + sw.Next(t) * Env(t, 0.0005f, 0.06f) * 0.5f)) * 0.7f;
        });

        // ---- Hit feedback ----
        Add("body", 0.09f, 4, () =>
        {
            var bp = new BP(1200, 1); var sw = new Sweep(240, 160, 0.09f);
            return t => (sw.Next(t) * Env(t, 0, 0.025f) * 0.5f + bp.P(N()) * Env(t, 0, 0.015f) * 0.3f) * 0.9f;
        });
        Add("head", 0.35f, 4, () =>
        {
            var hp = new OnePole(4000);
            return t => Sat(1.2f * (hp.HP(N()) * Env(t, 0, 0.002f) * 0.25f
                + Sin(650, t) * Env(t, 0.001f, 0.12f) * 0.45f + Sin(180, t) * Env(t, 0, 0.02f) * 0.4f
                + Sin(1950, t) * Env(t, 0.001f, 0.09f) * 0.5f + Sin(5380, t) * Env(t, 0.001f, 0.04f) * 0.18f
                + Sin(1794, t) * Env(t, 0.001f, 0.07f) * 0.2f)) * 0.6f;
        });
        int[] semis = { 0, 2, 4, 7, 12 };
        float[] chord = { 1.26f, 1.5f, 2f };
        for (int k = 1; k <= 5; k++)
        {
            float f = 660f * MathF.Pow(2, semis[k - 1] / 12f);
            bool ace = k == 5;
            Add("kill" + k, ace ? 0.8f : 0.45f, 2, () =>
            {
                var hp = new OnePole(6000);
                return t =>
                {
                    float s = (Sin(f, t) + 0.4f * Sin(2 * f, t) + 0.15f * Sin(3 * f, t)) * Env(t, 0.002f, 0.15f) * 0.45f
                              + hp.HP(N()) * Env(t, 0, 0.06f) * 0.08f + Sin(90, t) * Env(t, 0, 0.04f) * 0.35f;
                    if (ace)
                        for (int i = 1; i <= 3; i++)
                            s += Sin(f * chord[i - 1], t) * Env(t - 0.04f * i, 0.002f, 0.3f) * 0.25f;
                    return s;
                };
            });
        }

        // ---- Footsteps (4 variants) ----
        for (int v = 0; v < 4; v++)
            Add("step" + v, 0.12f, 3, () =>
            {
                var heel = new BP(180 + 20 * v, 1); var scuff = new BP(2500, 0.7f);
                return t => (heel.P(N()) * Env(t, 0, 0.015f) * 0.6f + Sin(90, t) * Env(t, 0, 0.02f) * 0.4f
                    + scuff.P(N()) * Env(t - 0.01f, 0.002f, 0.03f) * 0.25f) * 1.6f;
            });

        // ---- UI ----
        Add("tick", 0.06f, 2, () => t => (Sin(880, t) + 0.25f * Sin(2640, t)) * Env(t, 0.001f, 0.025f) * 0.35f);
        Add("track_contact", 0.055f, 1, () => t =>
            (Sin(620, t) + 0.15f * Sin(1240, t)) * Env(t, 0.006f, 0.011f) * 0.32f);
        Add("practice_complete", 0.25f, 1, () => t =>
            (Sin(520, t) * Env(t, 0.006f, 0.04f) + Sin(695, t) * Env(t - 0.075f, 0.008f, 0.05f)) * 0.28f);
        // Interface (1.18): soft and low, no bright harmonics. A click is a 60 ms "tock" whose pitch settles from 560 to
        // 470 Hz; a confirmation is two quiet rounded notes a fifth apart.
        Add("ui_hover", 0.055f, 1, () =>
        {
            var sweep = new Sweep(820, 590, 0.035f);
            return t => sweep.Next(t) * Env(t, 0.004f, 0.012f) * 0.22f;
        });
        Add("ui_click", 0.085f, 3, () => t =>
        {
            float f = 470f + 90f * MathF.Exp(-t / 0.012f);
            return MathF.Sin(2 * MathF.PI * f * t) * (1f - MathF.Exp(-t / 0.002f)) * MathF.Exp(-t / 0.016f) * 0.42f + Sin(170, t) * Env(t, 0.003f, 0.026f) * 0.15f;
        });
        Add("ui_confirm", 0.32f, 1, () => t =>
            (Sin(587, t) * (1f - MathF.Exp(-t / 0.004f)) * MathF.Exp(-t / 0.05f)
             + (t > 0.09f ? Sin(880, t) * (1f - MathF.Exp(-(t - 0.09f) / 0.004f)) * MathF.Exp(-(t - 0.09f) / 0.07f) : 0f)) * 0.35f);
        Add("go", 0.45f, 1, () =>
        {
            var sw = new BPSweep(500, 4000, 0.4f, 1.5f);
            return t => (Sin(587, t) * Env(t, 0.004f, 0.065f) + Sin(880, t) * Env(t - 0.065f, 0.006f, 0.11f)) * 0.32f
                + sw.Next(t, N()) * Env(t, 0.006f, 0.07f) * 0.14f;
        });
        Add("fail", 0.25f, 2, () => { var sw = new Sweep(220, 120, 0.25f); return t => sw.Next(t) * Env(t, 0, 0.11f) * 0.45f; });
        Add("damage", 0.12f, 2, () =>
        {
            var lp = new OnePole(1500); var sw = new Sweep(150, 70, 0.12f);
            return t => sw.Next(t) * Env(t, 0, 0.04f) * 0.6f + lp.LP(N()) * Env(t, 0, 0.03f) * 0.3f;
        });
        Add("death", 0.6f, 1, () =>
        {
            var lp = new OnePole(500); var sw = new Sweep(90, 40, 0.6f);
            return t => (sw.Next(t) * Env(t, 0.005f, 0.2f) * 0.7f + lp.LP(N()) * Env(t, 0.1f, 0.2f) * 0.4f) * 0.9f;
        });

        // ---- Agent flash cues: windup (plays at throw/trigger) and pop ----
        Add("phoenix_wind", 0.7f, 2, () =>
        {
            var sw = new BPSweep(800, 3000, 0.6f, 2f); var crack = new BP(1500, 2);
            return t => (sw.Next(t, N()) * (0.7f + 0.3f * Sin(12, t)) * 0.6f
                + crack.P(rng.NextDouble() < 0.0015 ? 1f : 0f) * 4f) * Env(t, 0.04f, 0.5f);
        });
        Add("breach_wind", 0.6f, 2, () =>
        {
            var crack = new BP(3000, 3); var lp = new OnePole(300);
            return t =>
            {
                float density = 0.0007f + 0.0025f * (t / 0.6f);
                return crack.P(rng.NextDouble() < density ? 1f : 0f) * 3.5f + Saw(60 + 60 * t / 0.6f, t) * 0.12f
                       + lp.LP(N()) * 0.25f + Sin(400 + 1200 * t / 0.6f, t) * 0.12f * (t / 0.6f);
            };
        });
        Add("kayo_wind", 0.8f, 2, () => t =>
        {
            // accelerating beeps: gaps shrink from ~200 ms to ~40 ms
            float phase = 7.5f * t + 9f * t * t;
            float frac = phase - MathF.Floor(phase);
            return frac < 0.3f ? (Sin(1800, t) + 0.3f * Sin(5400, t)) * 0.3f : 0f;
        });
        Add("skye_wind", 0.5f, 2, () =>
        {
            float ph = 0;
            return t =>
            {
                float carrier = 3000 - 1500 * t / 0.5f;
                ph += 2 * MathF.PI * carrier / SR;
                return MathF.Sin(ph + 4 * Sin(90, t)) * Env(t, 0.02f, 0.25f) * 0.35f;
            };
        });
        Add("yoru_wind", 0.6f, 2, () =>
        {
            var sw = new BPSweep(500, 3000, 0.6f, 3f);
            return t => sw.Next(t, N()) * Env(t, 0.5f, 0.1f) * 0.7f + (rng.NextDouble() < 0.0008 ? Sin(5000, t) * 0.4f : 0);
        });
        Add("vyse_wind", 0.5f, 2, () => t => Sin(600 + 1400 * t / 0.5f, t) * Sin(2300, t) * Env(t, 0.05f, 0.4f) * 0.35f);
        Add("gekko_wind", 0.8f, 2, () => t =>
        {
            float local = t % 0.16f;
            return local < 0.08f ? Sin(1200 + 1200 * local / 0.08f, t) * 0.3f * Env(local, 0.005f, 0.05f) : 0f;
        });
        Add("flashpop", 0.6f, 3, () =>
        {
            var hp = new OnePole(1000); var lp = new OnePole(300);
            return t => Sat((hp.HP(N()) * Env(t, 0.001f, 0.08f) * 0.6f + lp.LP(N()) * Env(t, 0.005f, 0.15f) * 0.7f
                + Sin(2500, t) * Env(t, 0.002f, 0.12f) * 0.25f) * 1.5f) * 0.7f;
        });
        Add("shatter", 0.4f, 2, () =>
        {
            var hp = new OnePole(3000);
            return t => (hp.HP(N()) * 0.6f + Sin(2900, t) * 0.2f + Sin(4600, t) * 0.15f + Sin(6300, t) * 0.1f) * Env(t, 0.001f, 0.2f) * 0.7f;
        });

    }

    public bool Has(string name) => streams.ContainsKey(name) || recorded.ContainsKey(name);

    public void Play(string name, float vol = 1f, float pitch = 1f)
    {
        vol *= GameGain(name);
        if (Volume <= 0 || vol <= 0 || Pick(name) is not { } s) return;
        if (name is "miss" or "fail")
        {
            ulong now = Time.GetTicksMsec();
            if (now < nextMissCue) return;
            nextMissCue = now + 230;
        }
        var pool = IsAbilityCue(name) ? cues2D : players2D;
        var p = pool.FirstOrDefault(p => !p.Playing) ?? pool[next2D = (next2D + 1) % pool.Count];
        p.Stream = s;
        p.VolumeDb = Mathf.LinearToDb(Mathf.Max(1e-4f, Volume * vol));
        p.PitchScale = Mathf.Clamp(pitch, 0.1f, 4f);
        p.Play();
    }

    /// <summary>Positional sound with VALORANT-like flat attenuation (volume floor, fade near max range).</summary>
    public void PlayAt(string name, Vector3 pos, Vector3 listener, float maxRange = 40f, float floor = 0.45f, float vol = 1f, float pitchJitter = 0f)
    {
        vol *= GameGain(name);
        if (Volume <= 0 || vol <= 0 || maxRange <= 0 || pos.DistanceSquaredTo(listener) >= maxRange * maxRange
            || Pick(name) is not { } s) return;
        float g = DistanceGain(pos.DistanceTo(listener), maxRange, floor);
        var pool = IsAbilityCue(name) ? cues3D : players3D;
        var p = pool.FirstOrDefault(p => !p.Playing) ?? pool[next3D = (next3D + 1) % pool.Count];
        spatial[p] = (maxRange, floor, vol);
        p.Stream = s;
        p.GlobalPosition = pos;
        p.VolumeDb = Mathf.LinearToDb(Mathf.Max(1e-4f, Volume * vol * g));
        p.PitchScale = Mathf.Clamp(1f + (pitchJitter > 0 ? ((float)Random.Shared.NextDouble() * 2 - 1) * pitchJitter : 0f), 0.1f, 4f);
        p.Play();
    }

    // ---------------- synthesis helpers ----------------
    static float Sin(float hz, float t) => MathF.Sin(2 * MathF.PI * hz * t);
    static float Saw(float hz, float t) { float p = hz * t; return 2 * (p - MathF.Floor(p)) - 1; }
    static float Sat(float x) => MathF.Tanh(x);
    static float Env(float t, float atk, float tau) => t < 0 ? 0 : t < atk ? t / atk : MathF.Exp(-(t - atk) / tau);

    sealed class OnePole
    {
        float y;
        readonly float a;
        public OnePole(float fc) => a = 1 - MathF.Exp(-2 * MathF.PI * fc / SR);
        public float LP(float x) => y += a * (x - y);
        public float HP(float x) => x - LP(x);
    }

    sealed class BP
    {
        float b0, b2, a1, a2, x1, x2, y1, y2;
        public BP(float fc, float q) => Set(fc, q);
        public void Set(float fc, float q)
        {
            float w = 2 * MathF.PI * fc / SR, al = MathF.Sin(w) / (2 * q), a0 = 1 + al;
            b0 = al / a0; b2 = -al / a0; a1 = -2 * MathF.Cos(w) / a0; a2 = (1 - al) / a0;
        }
        public float P(float x) { float y = b0 * x + b2 * x2 - a1 * y1 - a2 * y2; x2 = x1; x1 = x; y2 = y1; y1 = y; return y; }
    }

    /// <summary>Sine whose frequency glides exponentially from f0 to f1 over <c>dur</c> (phase-accumulated).</summary>
    sealed class Sweep(float f0, float f1, float dur)
    {
        float ph;
        public float Next(float t)
        {
            float k = Math.Clamp(t / dur, 0, 1);
            ph += 2 * MathF.PI * (f0 * MathF.Pow(f1 / f0, k)) / SR;
            return MathF.Sin(ph);
        }
    }

    /// <summary>Noise through a band-pass whose centre sweeps f0→f1.</summary>
    sealed class BPSweep(float f0, float f1, float dur, float q)
    {
        readonly BP bp = new(f0, q);
        int n;
        public float Next(float t, float noise)
        {
            if ((n++ & 63) == 0) bp.Set(f0 + (f1 - f0) * Math.Clamp(t / dur, 0, 1), q);
            return bp.P(noise);
        }
    }

    void Add(string name, float seconds, int voices, Func<Func<float, float>> make)
    {
        if (recorded.ContainsKey(name)) return;
        var f = make();
        int n = (int)(seconds * SR);
        // Two passes: render, measure the true peak, then scale hot recipes (bolt, steps, wind cues) under
        // -1 dBFS instead of hard-clipping them at int16 — same sounds, no crunchy distortion.
        var samples = new float[n];
        float peak = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / SR;
            float fade = Math.Min(1f, (n - i) / 300f);
            float x = f(t);
            if (float.IsNaN(x)) x = 0;
            x *= fade;
            samples[i] = x;
            peak = Math.Max(peak, Math.Abs(x));
        }
        float scale = peak > 0.89f ? 0.89f / peak : 1f;
        var data = new byte[n * 2];
        for (int i = 0; i < n; i++)
        {
            short v = (short)(Math.Clamp(samples[i] * scale, -1f, 1f) * short.MaxValue);
            data[2 * i] = (byte)(v & 0xff);
            data[2 * i + 1] = (byte)((v >> 8) & 0xff);
        }
        streams[name] = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = (int)SR, Stereo = false, Data = data };
    }
}
