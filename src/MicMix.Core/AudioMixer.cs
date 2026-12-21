using NAudio.Dsp;
using NAudio.Wave;

namespace MicMix.Core;

// One capture clock per input, bounded buffers. All conversion happens on the render thread.
// Each capture device runs on its own clock, never exactly the render clock (typically ±50–300 ppm).
// A fixed-ratio pipeline slowly drifts into overflow (dropped audio) or underflow (gaps), so the
// resampling ratio is continuously trimmed (max ±0.5 %, inaudible) to hold a constant cushion.
// The cushion itself adapts: it must cover the largest render read plus the largest capture packet
// (both vary by driver and scheduling), and grows after any gap, then slowly shrinks back.
public sealed class CaptureBuffer : ISampleProvider
{
    public const double MinTargetMs = 20, MaxTargetMs = 80, OverflowMarginMs = 60;
    private const double MaxCorrection = .005, GainPerMs = .0002, SmoothingMs = 1000, PeakDecayMs = 30000, TargetRelaxPerMs = 1.0 / 10000, GapStepMs = 5;
    private readonly object sync = new();
    private readonly BufferedWaveProvider buffer;
    private readonly ISampleProvider source;
    private readonly WdlResampler resampler = new();
    private readonly WaveFormat inputFormat;
    private readonly int sourceRate;
    private double smoothedMs = MinTargetMs, correction, targetMs = MinTargetMs, gapMarginMs, peakReadMs, peakPacketMs;
    private bool primed;
    private long dropped, underruns;
    /// <summary>Old audio discarded because the consumer stalled.</summary>
    public long DroppedBlocks => Interlocked.Read(ref dropped);
    /// <summary>Gaps caused by the capture delivering less than the render clock consumed.</summary>
    public long Underruns => Interlocked.Read(ref underruns);
    public double LatencyMs => Volatile.Read(ref smoothedMs);
    public double TargetLatencyMs => Volatile.Read(ref targetMs);
    public double CorrectionPpm => Volatile.Read(ref correction) * 1e6;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AudioMixer.SampleRate, 2);
    public CaptureBuffer(WaveFormat input)
    {
        inputFormat = input;
        buffer = new(input) { BufferDuration = TimeSpan.FromMilliseconds(250), ReadFully = false, DiscardOnBufferOverflow = true };
        ISampleProvider samples = buffer.ToSampleProvider();
        if (samples.WaveFormat.Channels != 2) samples = new StereoFold(samples);
        source = samples;
        sourceRate = samples.WaveFormat.SampleRate;
        // Anti-alias filter only when downsampling; at 1:1 it would toggle around the trimmed ratio.
        resampler.SetMode(true, sourceRate > AudioMixer.SampleRate ? 2 : 0, false);
        resampler.SetFilterParms();
        resampler.SetFeedMode(false);
        resampler.SetRates(sourceRate, AudioMixer.SampleRate);
    }
    public void Add(byte[] data, int count)
    {
        lock (sync)
        {
            // Discard OLD audio after a stalled consumer rather than replaying a growing backlog.
            if (buffer.BufferedDuration.TotalMilliseconds > targetMs + OverflowMarginMs) { buffer.ClearBuffer(); primed = false; Interlocked.Increment(ref dropped); }
            var max = inputFormat.AverageBytesPerSecond * 100 / 1000;
            max -= max % inputFormat.BlockAlign;
            var offset = Math.Max(0, count - max);
            buffer.AddSamples(data, offset, count - offset);
            peakPacketMs = Math.Max(peakPacketMs, (count - offset) * 1000.0 / inputFormat.AverageBytesPerSecond);
        }
    }
    public int Read(float[] samples, int offset, int count)
    {
        lock (sync)
        {
            int frames = count / 2;
            double readMs = frames * 1000.0 / AudioMixer.SampleRate;
            double fill = buffer.BufferedDuration.TotalMilliseconds;
            double decay = Math.Exp(-readMs / PeakDecayMs);
            peakReadMs = Math.Max(readMs, peakReadMs * decay);
            peakPacketMs *= decay;
            gapMarginMs = Math.Max(0, gapMarginMs - readMs * TargetRelaxPerMs);
            targetMs = Math.Clamp(Math.Max(MinTargetMs, peakReadMs + peakPacketMs + 2) + gapMarginMs, MinTargetMs, MaxTargetMs);
            if (!primed)
            {
                // Build the cushion before playing, so jitter does not turn into a stream of tiny gaps.
                if (fill < targetMs) { Array.Clear(samples, offset, count); return count; }
                primed = true; smoothedMs = fill;
            }
            double alpha = 1 - Math.Exp(-readMs / SmoothingMs);
            smoothedMs += (fill - smoothedMs) * alpha;
            correction = Math.Clamp((smoothedMs - targetMs) * GainPerMs, -MaxCorrection, MaxCorrection);
            // Too much buffered -> consume input slightly faster, and vice versa.
            resampler.SetRates(sourceRate * (1 + correction), AudioMixer.SampleRate);
            int needed = resampler.ResamplePrepare(frames, 2, out float[] input, out int inputOffset);
            int got = needed > 0 ? source.Read(input, inputOffset, needed * 2) / 2 : 0;
            int produced = resampler.ResampleOut(samples, offset, got, frames, 2);
            if (produced < frames)
            {
                Array.Clear(samples, offset + produced * 2, (frames - produced) * 2);
                // The cushion was too small for this device: grow it, then rebuild it before resuming.
                gapMarginMs = Math.Min(MaxTargetMs, gapMarginMs + GapStepMs);
                primed = false; Interlocked.Increment(ref underruns);
            }
            return count;
        }
    }
    public void Clear() { lock (sync) { buffer.ClearBuffer(); primed = false; } }

    private sealed class StereoFold(ISampleProvider source) : ISampleProvider
    {
        private float[] scratch = [];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);
        public int Read(float[] target, int offset, int count)
        {
            int channels = source.WaveFormat.Channels, frames = count / 2;
            if (scratch.Length < frames * channels) scratch = new float[frames * channels];
            var read = source.Read(scratch, 0, frames * channels) / channels;
            for (var i = 0; i < read; i++)
            {
                int p = i * channels;
                float left = scratch[p], right = channels == 1 ? left : scratch[p + 1];
                // Conventional Windows surround order: FL, FR, C, LFE, rear/side pairs.
                if (channels >= 3) { left += scratch[p + 2] * .7071f; right += scratch[p + 2] * .7071f; }
                for (var c = 4; c < channels; c++)
                    if (c % 2 == 0) left += scratch[p + c] * .5f; else right += scratch[p + c] * .5f;
                target[offset + 2 * i] = left; target[offset + 2 * i + 1] = right;
            }
            return read * 2;
        }
    }
}

public sealed class AudioMixer : ISampleProvider
{
    public const int SampleRate = 48000;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);
    private ISampleProvider? microphone, pc;
    private float[] micScratch = [], pcScratch = [];
    private volatile bool enabled;
    private volatile float microphoneVolume = 1, pcVolume = .35f;
    private readonly PeakLimiter limiter = new();
    private readonly VoiceDucker ducker = new();
    private readonly PcLeveler leveler = new();
    private volatile bool levelPc;
    private volatile bool duckingEnabled;
    private volatile float duckingLevel = .3f;
    private float gate;
    public float MicrophonePeak { get; private set; }
    public float PcPeak { get; private set; }
    public float OutputPeak { get; private set; }
    public bool Limiting { get; private set; }
    /// <summary>True while the PC branch is lowered because the microphone carries a voice.</summary>
    public bool Ducking { get; private set; }
    /// <summary>Keeps loud PC audio from covering the microphone.</summary>
    public bool LevelPc { get => levelPc; set => levelPc = value; }
    /// <summary>True while loud PC audio is being turned down.</summary>
    public bool PcLowered { get; private set; }
    public bool DuckingEnabled { get => duckingEnabled; set => duckingEnabled = value; }
    /// <summary>Share of the PC volume kept while speaking.</summary>
    public float DuckingLevel { get => duckingLevel; set => duckingLevel = float.IsFinite(value) ? Math.Clamp(value, 0, 1) : .3f; }
    public long FramesRendered { get; private set; }
    public bool PcEnabled { get => enabled; set => enabled = value; }
    public float MicrophoneVolume { get => microphoneVolume; set => microphoneVolume = float.IsFinite(value) ? Math.Clamp(value, 0, 2) : 1; }
    public float PcVolume { get => pcVolume; set => pcVolume = float.IsFinite(value) ? Math.Clamp(value, 0, 2) : .35f; }
    public void SetMicrophone(ISampleProvider? source) => Volatile.Write(ref microphone, Validate(source));
    public void SetPc(ISampleProvider? source) => Volatile.Write(ref pc, Validate(source));
    private static ISampleProvider? Validate(ISampleProvider? source)
    {
        if (source != null && (source.WaveFormat.SampleRate != SampleRate || source.WaveFormat.Channels != 2))
            throw new ArgumentException("Le mixeur attend du 48 kHz stéréo float.");
        return source;
    }
    public int Read(float[] target, int offset, int count)
    {
        if (count % 2 != 0) throw new ArgumentException("Trames stéréo incomplètes.");
        if (micScratch.Length < count) { micScratch = new float[count]; pcScratch = new float[count]; }
        Fill(Volatile.Read(ref microphone), micScratch, count);
        // Always consume PC input, including OFF, to avoid replaying muted audio at the next ON.
        Fill(Volatile.Read(ref pc), pcScratch, count);
        float micGain = microphoneVolume, pcGain = pcVolume;
        float micPeak = 0, pcPeak = 0, outputPeak = 0;
        bool limiting = false;
        // A microphone turned down to 0 is not heard, so it must not lower the PC audio either.
        bool duck = duckingEnabled && micGain > 0;
        float duckLevel = duckingLevel;
        bool level = levelPc, lowered = false;
        for (int i = 0; i < count; i += 2)
        {
            // 4 ms anti-click ramp. The mic path never depends on this gate.
            gate = Math.Clamp(gate + (enabled ? 1f : -1f) / 192, 0, 1);
            float ml = Finite(micScratch[i]), mr = Finite(micScratch[i + 1]);
            float duckGain = ducker.Next(ml, mr, duck, duckLevel);
            ml *= micGain; mr *= micGain;
            float pl = Finite(pcScratch[i]) * pcGain, pr = Finite(pcScratch[i + 1]) * pcGain;
            if (level) lowered |= leveler.Process(ref pl, ref pr) < .9f;
            pl *= duckGain; pr *= duckGain; // After levelling, which would otherwise undo it.
            micPeak = Math.Max(micPeak, Math.Max(Math.Abs(ml), Math.Abs(mr)));
            pcPeak = Math.Max(pcPeak, Math.Max(Math.Abs(pl), Math.Abs(pr)));
            float l = ml + pl * gate, r = mr + pr * gate;
            limiting |= limiter.Process(ref l, ref r) < .999f;
            target[offset + i] = l; target[offset + i + 1] = r;
            outputPeak = Math.Max(outputPeak, Math.Max(Math.Abs(l), Math.Abs(r)));
        }
        MicrophonePeak = micPeak; PcPeak = pcPeak; OutputPeak = outputPeak; Limiting = limiting; Ducking = duck && enabled && ducker.Speaking; PcLowered = lowered && enabled;
        FramesRendered += count / 2;
        return count;
    }
    private static float Finite(float x) => float.IsFinite(x) ? Math.Clamp(x, -8, 8) : 0;
    private static void Fill(ISampleProvider? source, float[] buffer, int count)
    {
        int read = source?.Read(buffer, 0, count) ?? 0;
        if (read < count) Array.Clear(buffer, read, count - read);
    }
}
