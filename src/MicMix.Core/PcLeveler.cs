namespace MicMix.Core;

// Keeps loud PC audio near speech level. A peak limiter is not enough: a loud video stays far above
// the voice on average, and limiting the finished mix lowers the voice along with it. Only loud
// passages are turned down; quiet audio is never raised. The peak stage covers sudden starts.
public sealed class PcLeveler
{
    private const double MaxRms = .126; // -18 dBFS, about the level of a clear voice
    private const double MaxPeak = .6;
    private static readonly double Attack = Coefficient(.05), Release = Coefficient(1.5);
    private readonly PeakLimiter peaks = new((float)MaxPeak);
    private double power;
    /// <summary>Levels one PC frame in place, returns the gain applied.</summary>
    public float Process(ref float left, ref float right)
    {
        double now = (left * (double)left + right * (double)right) / 2;
        power += (now - power) * (now > power ? Attack : Release);
        // The asymmetric average reads above the true RMS on any varying signal, so it never lets more through.
        float gain = power > MaxRms * MaxRms ? (float)(MaxRms / Math.Sqrt(power)) : 1;
        left *= gain; right *= gain;
        return gain * peaks.Process(ref left, ref right);
    }
    private static double Coefficient(double seconds) => 1 - Math.Exp(-1 / (seconds * AudioMixer.SampleRate));
}
