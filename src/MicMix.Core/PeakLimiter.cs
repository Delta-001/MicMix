namespace MicMix.Core;

// Look-ahead limiter: the output is delayed by 2 ms, so the gain is already down when a peak arrives
// instead of jumping on it (audible distortion). The gain is a sliding minimum averaged over the same
// window, hence always low enough for the sample being played.
public sealed class PeakLimiter
{
    public const int Lookahead = 96;
    private readonly float ceiling;
    private const float ReleasePerSample = .0001f;
    private readonly float[] left = new float[Lookahead], right = new float[Lookahead], held = new float[Lookahead];
    // Monotonic queue of candidate minima: constant cost per sample.
    private readonly (long Index, float Gain)[] minima = new (long, float)[Lookahead];
    private int head, size;
    private long index;
    private float current = 1;
    private double sum = Lookahead;
    public PeakLimiter(float ceiling = .98f) { this.ceiling = ceiling; Array.Fill(held, 1); }
    /// <summary>Pushes one frame, replaces it by the limited frame from <see cref="Lookahead"/> - 1 samples ago. Returns the gain.</summary>
    public float Process(ref float l, ref float r)
    {
        float peak = Math.Max(Math.Abs(l), Math.Abs(r));
        float required = peak > ceiling ? ceiling / peak : 1;
        if (size > 0 && minima[head].Index <= index - Lookahead) { head = (head + 1) % Lookahead; size--; }
        while (size > 0 && minima[(head + size - 1) % Lookahead].Gain >= required) size--;
        minima[(head + size++) % Lookahead] = (index, required);
        current = Math.Min(minima[head].Gain, current + ReleasePerSample);
        int slot = (int)(index % Lookahead);
        sum += current - (double)held[slot]; held[slot] = current;
        left[slot] = l; right[slot] = r;
        index++;
        int oldest = (int)(index % Lookahead);
        float gain = (float)Math.Min(1, sum / Lookahead);
        l = Math.Clamp(left[oldest] * gain, -ceiling, ceiling);
        r = Math.Clamp(right[oldest] * gain, -ceiling, ceiling);
        return gain;
    }
}
