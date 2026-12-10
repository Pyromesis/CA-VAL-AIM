using CaValAim.Core;

namespace CaValAim.Analysis;

/// <summary>A bounded, temporary sensitivity experiment driven by first-shot misses.</summary>
public sealed class LiveSensitivity(float baseline, float startedAt, float? lastCandidate = null)
{
    public readonly record struct Evidence(float From, float At, int Attempts, int Hits, int Over, int Under,
        int OverPrimary = 0, int UnderPrimary = 0);
    public float Baseline { get; } = baseline;
    public float Candidate { get; private set; } = lastCandidate ?? baseline;
    public float Since { get; private set; } = startedAt;
    public bool Active { get; private set; } = true;
    public int Steps { get; private set; }
    public Evidence LastEvidence { get; private set; }
    int direction;

    public void Stop() => Active = false;

    public bool TryAdjust(Evidence e, float now)
    {
        if (!Active || e.From < Since || e.At < Since + 5 || e.At <= LastEvidence.At) return false;
        LastEvidence = e;
        // Two routes to conclusive evidence: repeated first-shot misses in one direction, or repeated
        // primaries ending past/short in one direction. The second matters for players who overshoot the
        // primary and then correct onto the target: their shots hit, but the stopping point is still biased,
        // and a miss-only signal would leave their sensitivity untouched forever.
        int biasedMiss = e.Over + e.Under;
        int biasedPrim = e.OverPrimary + e.UnderPrimary;
        bool missOk = e.Attempts >= 6 && biasedMiss >= 4 && biasedMiss * 5 >= e.Attempts
            && Math.Max(e.Over, e.Under) * 4 >= biasedMiss * 3;
        bool primOk = e.Attempts >= 8 && biasedPrim >= 5 && biasedPrim * 5 >= e.Attempts
            && Math.Max(e.OverPrimary, e.UnderPrimary) * 4 >= biasedPrim * 3;
        if (!missOk && !primOk) return false;
        int next = primOk && !missOk
            ? (e.UnderPrimary > e.OverPrimary ? 1 : -1)
            : missOk && !primOk
                ? (e.Under > e.Over ? 1 : -1)
                : (e.Under + e.UnderPrimary > e.Over + e.OverPrimary ? 1 : -1);
        float step = direction != 0 && direction != next ? .015f : .03f;
        float low = Math.Max(SensInput.Min, Baseline * .88f), high = Math.Min(SensInput.Max, Baseline * 1.12f);
        float value = Math.Clamp(MathF.Round(Candidate * (1f + next * step), 4), low, high);
        if (Math.Abs(value - Candidate) < .0001f) return false;
        Candidate = value;
        Since = now;
        direction = next;
        Steps++;
        return true;
    }
}
