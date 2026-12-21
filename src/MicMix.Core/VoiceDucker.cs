namespace MicMix.Core;

// Lowers the PC branch while the microphone carries a voice. Works on 10 ms levels, never on the
// microphone signal itself. The noise floor is tracked so a fan or a noisy microphone does not
// hold the PC audio down, and short clicks (keyboard, mouse) are ignored.
public sealed class VoiceDucker
{
    private const int Window = AudioMixer.SampleRate / 100;
    private const double MinThresholdDb = -50, AboveFloorDb = 10, MaxFloorDb = -35, FloorRisePerWindowDb = .02, SilenceDb = -90;
    private const int OnsetWindows = 3, HoldWindows = 50;
    private static readonly float Attack = Coefficient(.03), Release = Coefficient(.25);
    private double energy, floorDb = -60;
    private int samples, loud, hold;
    private float gain = 1;
    public bool Speaking => hold > 0;
    /// <summary>Feeds one microphone frame, returns the gain to apply to the PC frame.</summary>
    public float Next(float left, float right, bool enabled, float level)
    {
        energy += (left * (double)left + right * (double)right) / 2;
        if (++samples == Window) Analyse();
        float target = enabled && Speaking ? level : 1;
        gain += (target - gain) * (target < gain ? Attack : Release);
        return gain;
    }
    private void Analyse()
    {
        double db = Math.Max(SilenceDb, 10 * Math.Log10(energy / Window + 1e-12));
        energy = 0; samples = 0;
        floorDb = db < floorDb ? db : Math.Min(MaxFloorDb, Math.Min(db, floorDb + FloorRisePerWindowDb));
        loud = db > Math.Max(MinThresholdDb, floorDb + AboveFloorDb) ? loud + 1 : 0;
        if (loud >= OnsetWindows) hold = HoldWindows; else if (hold > 0) hold--;
    }
    private static float Coefficient(double seconds) => (float)(1 - Math.Exp(-1 / (seconds * AudioMixer.SampleRate)));
}
