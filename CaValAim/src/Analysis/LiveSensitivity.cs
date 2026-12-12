using CaValAim.Core;

namespace CaValAim.Analysis;

/// <summary>A bounded, temporary sensitivity experiment driven by first-shot misses. Evidence arrives as
/// per-poll deltas (new attempts since the previous poll) and accumulates here until an adjustment fires:
/// slow drills (peek pace, short free-play cycles) therefore still reach conclusive totals instead of
/// resetting every 15-second window.</summary>
public sealed class LiveSensitivity(float baseline, float startedAt, float? lastCandidate = null)
{
    /// <param name="BiasR">Mean signed landing error over this poll's new attempts, in target radii
    /// (+ past centre). 0 when only counts were measured: step sizing then falls back to count evidence.</param>
    public readonly record struct Evidence(float From, float At, int Attempts, int Hits, int Over, int Under,
        int OverPrimary = 0, int UnderPrimary = 0, float BiasR = 0);
    public float Baseline { get; } = baseline;
    public float Candidate { get; private set; } = lastCandidate ?? baseline;
    public float Since { get; private set; } = startedAt;
    public bool Active { get; private set; } = true;
    public int Steps { get; private set; }
    public Evidence LastEvidence { get; private set; }
    int direction;
    float step = .03f;
    // Accumulated since the last adjustment (or search start): the thresholds below judge this total.
    int accAttempts, accHits, accOver, accUnder, accOverPrim, accUnderPrim;
    float accBiasSum;

    public void Stop() => Active = false;

    void ResetAccumulated()
    {
        accAttempts = accHits = accOver = accUnder = accOverPrim = accUnderPrim = 0;
        accBiasSum = 0;
    }

    public bool TryAdjust(Evidence e, float now)
    {
        if (!Active || e.From < Since || e.At < Since + 5 || e.At <= LastEvidence.At) return false;
        LastEvidence = e;
        accAttempts += Math.Max(0, e.Attempts); accHits += Math.Max(0, e.Hits);
        accOver += Math.Max(0, e.Over); accUnder += Math.Max(0, e.Under);
        accOverPrim += Math.Max(0, e.OverPrimary); accUnderPrim += Math.Max(0, e.UnderPrimary);
        if (e.Attempts > 0) accBiasSum += e.BiasR * e.Attempts;
        // Two routes to conclusive evidence: repeated first-shot misses in one direction, or repeated
        // primaries ending past/short in one direction. The second matters for players who overshoot the
        // primary and then correct onto the target: their shots hit, but the stopping point is still biased,
        // and a miss-only signal would leave their sensitivity untouched forever.
        int biasedMiss = accOver + accUnder;
        int biasedPrim = accOverPrim + accUnderPrim;
        bool missOk = accAttempts >= 6 && biasedMiss >= 4 && biasedMiss * 5 >= accAttempts
            && Math.Max(accOver, accUnder) * 4 >= biasedMiss * 3;
        bool primOk = accAttempts >= 5 && biasedPrim >= 4 && biasedPrim * 5 >= accAttempts
            && Math.Max(accOverPrim, accUnderPrim) * 4 >= biasedPrim * 3;
        if (!missOk && !primOk) return false;
        int next = primOk && !missOk
            ? (accUnderPrim > accOverPrim ? 1 : -1)
            : missOk && !primOk
                ? (accUnder > accOver ? 1 : -1)
                : (accUnder + accUnderPrim > accOver + accOverPrim ? 1 : -1);
        // Step size follows the measured landing bias when there is one (a player landing a radius past centre
        // needs a bigger move than one landing just past the edge), grows while evidence keeps pointing the
        // same way, and shrinks permanently on every direction flip: the candidate settles onto the optimum
        // instead of oscillating ±3% around it forever. Bounds match the coach's ±18% single-step guardrail.
        float biasR = accAttempts > 0 ? accBiasSum / accAttempts : e.BiasR;
        float implied = MathF.Abs(biasR) > .01f ? Math.Clamp(.02f + .05f * MathF.Abs(biasR), .02f, .09f) : step;
        if (direction != 0 && direction != next)
            step = Math.Max(.006f, Math.Min(step * .6f, implied * .6f));
        else
            step = Math.Clamp(Math.Max(implied, step * 1.25f), .006f, .09f);
        float low = Math.Max(SensInput.Min, Baseline * .82f), high = Math.Min(SensInput.Max, Baseline * 1.18f);
        float value = Math.Clamp(MathF.Round(Candidate * (1f + next * step), 4), low, high);
        if (Math.Abs(value - Candidate) < .0001f) { ResetAccumulated(); return false; } // saturated at the band bound
        Candidate = value;
        Since = now;
        direction = next;
        Steps++;
        ResetAccumulated();
        return true;
    }
}
