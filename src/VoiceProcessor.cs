using System;

namespace Sonora
{
    public enum PitchScale { Chromatic, Major, Minor }

    // UI hands off a cloned snapshot; the audio thread never reads mutable UI controls.
    public sealed class DspSettings
    {
        public double InputGainDb = 0, OutputGainDb = -3;
        public bool GateEnabled = true;
        public double GateThresholdDb = -50;
        public bool HighPassEnabled = true;
        public double HighPassHz = 85;
        public double LowDb = 0, PresenceDb = 0, AirDb = 0;
        public bool CompressorEnabled = true;
        public double CompressorThresholdDb = -18, CompressorRatio = 3;
        public double Saturation = 0;
        public bool AutoTuneEnabled = false;
        public int RootNote = 0;
        public PitchScale Scale = PitchScale.Chromatic;
        public double TuneAmount = 1, RetuneMs = 45;
        public double DelayMix = 0, DelayMs = 180, DelayFeedback = 0.22;
        public double ReverbMix = 0;

        public DspSettings Clone() { return (DspSettings)MemberwiseClone(); }

        internal DspSettings SafeCopy()
        {
            DspSettings s = Clone();
            s.InputGainDb = Clamp(s.InputGainDb, -24, 24);
            s.OutputGainDb = Clamp(s.OutputGainDb, -48, 6);
            s.GateThresholdDb = Clamp(s.GateThresholdDb, -80, -15);
            s.HighPassHz = Clamp(s.HighPassHz, 30, 250);
            s.LowDb = Clamp(s.LowDb, -12, 12);
            s.PresenceDb = Clamp(s.PresenceDb, -12, 12);
            s.AirDb = Clamp(s.AirDb, -12, 12);
            s.CompressorThresholdDb = Clamp(s.CompressorThresholdDb, -48, 0);
            s.CompressorRatio = Clamp(s.CompressorRatio, 1, 12);
            s.Saturation = Clamp(s.Saturation, 0, 1);
            s.RootNote = ((s.RootNote % 12) + 12) % 12;
            if (!Enum.IsDefined(typeof(PitchScale), s.Scale)) s.Scale = PitchScale.Chromatic;
            s.TuneAmount = Clamp(s.TuneAmount, 0, 1);
            s.RetuneMs = Clamp(s.RetuneMs, 0, 300);
            s.DelayMix = Clamp(s.DelayMix, 0, 0.7);
            s.DelayMs = Clamp(s.DelayMs, 25, 900);
            s.DelayFeedback = Clamp(s.DelayFeedback, 0, 0.8);
            s.ReverbMix = Clamp(s.ReverbMix, 0, 0.65);
            return s;
        }

        internal static double Clamp(double x, double lo, double hi)
        {
            if (Double.IsNaN(x) || Double.IsInfinity(x)) return lo;
            return Math.Max(lo, Math.Min(hi, x));
        }
    }

    /// <summary>
    /// Mono vocal channel strip. The pitch corrector resamples the actual input with two
    /// overlapping, Hann-windowed variable-delay grains. It is monophonic and changes
    /// formants; it is not a replacement for a studio formant-preserving pitch editor.
    /// LatencySamples reports the current upper bound of the pitch delay, not measured
    /// device RTT. Grains span two fundamental periods, so bass notes need more delay.
    /// </summary>
    public sealed class VoiceProcessor
    {
        private readonly int sampleRate, decimation, pitchWindow, pitchMinDelay;
        private const int AnalysisHop = 64, AnalysisComparison = 128;
        private volatile DspSettings settings = new DspSettings();
        private DspSettings configured;
        private readonly Biquad highPass = new Biquad(), low = new Biquad();
        private readonly Biquad presence = new Biquad(), air = new Biquad();
        private readonly float[] pitchBuffer, detectorBuffer = new float[512], delayBuffer;
        private readonly double[] difference = new double[256];
        private readonly Comb[] room;
        private int pitchWrite, detectorWrite, detectorCount, decimateCount, analyzeCount;
        private int delayWrite;
        private double decimateSum, pitchPhase, pitchRatio = 1, targetRatio = 1, tuneMix;
        private double grainSpan, targetGrainSpan;
        private double gateEnvelope, gateGain = 1, compressorEnvelope, compressorGain = 1;
        private double limiterGain = 1, inputGain = 1, outputGain = 1;
        private double attackEnvelope, releaseEnvelope, gateAttack, gateRelease, limiterRelease;
        private int unvoicedSamples;

        public double PitchHz { get; private set; }
        public double Confidence { get; private set; }
        public int TargetMidiNote { get; private set; }
        public double Cents { get; private set; }
        public double InputPeak { get; private set; }
        public double OutputPeak { get; private set; }
        public double CompressionReductionDb { get; private set; }
        public int LatencySamples { get { return settings.AutoTuneEnabled && settings.TuneAmount > 0 ? (int)Math.Ceiling(grainSpan) + pitchMinDelay : 0; } }

        public DspSettings Settings
        {
            get { return settings.Clone(); }
            set { settings = (value ?? new DspSettings()).SafeCopy(); }
        }

        public VoiceProcessor(int sampleRate)
        {
            if (sampleRate < 16000 || sampleRate > 192000)
                throw new ArgumentOutOfRangeException("sampleRate", "Use 16000 a 192000 Hz.");
            this.sampleRate = sampleRate;
            decimation = Math.Max(1, (int)Math.Round(sampleRate / 12000.0));
            // Keep two complete periods even at the 70 Hz detector floor. The old
            // fixed 512-sample floor silently added 32 ms at headset sample rates.
            pitchWindow = (int)Math.Ceiling(sampleRate * 2.0 / 70);
            pitchMinDelay = Math.Max(4, sampleRate / 4000);
            pitchBuffer = new float[pitchWindow + pitchMinDelay + 8];
            grainSpan = targetGrainSpan = sampleRate * 0.012;
            delayBuffer = new float[sampleRate + 4];
            room = new Comb[] { new Comb(sampleRate, 0.0297), new Comb(sampleRate, 0.0371),
                new Comb(sampleRate, 0.0411), new Comb(sampleRate, 0.0437) };
            attackEnvelope = Coefficient(2);
            releaseEnvelope = Coefficient(85);
            gateAttack = Coefficient(3);
            gateRelease = Coefficient(75);
            limiterRelease = Coefficient(60);
            TargetMidiNote = -1;
        }

        private double Coefficient(double ms) { return Math.Exp(-1.0 / (sampleRate * ms * 0.001)); }

        private void Configure(DspSettings s)
        {
            inputGain = Math.Pow(10, s.InputGainDb / 20);
            outputGain = Math.Pow(10, s.OutputGainDb / 20);
            highPass.Configure(0, sampleRate, s.HighPassHz, 0, 0.707);
            low.Configure(1, sampleRate, 140, s.LowDb, 0.707);
            presence.Configure(2, sampleRate, 2800, s.PresenceDb, 0.9);
            air.Configure(3, sampleRate, Math.Min(9000, sampleRate * 0.4), s.AirDb, 0.707);
            configured = s;
        }

        public void Process(float[] input, float[] output, int count)
        {
            if (input == null || output == null) throw new ArgumentNullException("input/output");
            if (count < 0 || count > input.Length || count > output.Length) throw new ArgumentOutOfRangeException("count");
            DspSettings s = settings;
            if (!Object.ReferenceEquals(s, configured)) Configure(s);
            double inPeak = 0, outPeak = 0;
            double gateThreshold = Math.Pow(10, s.GateThresholdDb / 20);
            double retune = s.RetuneMs <= 0 ? 0 : Coefficient(s.RetuneMs);
            double grainSmoothing = Coefficient(30);
            double saturationDrive = 1 + s.Saturation * 5;
            double saturationNorm = Math.Tanh(saturationDrive);
            int delaySamples = (int)(sampleRate * s.DelayMs * 0.001);
            double maxReduction = 0;
            for (int i = 0; i < count; i++)
            {
                double x = input[i];
                if (Double.IsNaN(x) || Double.IsInfinity(x)) x = 0;
                x = Math.Max(-8, Math.Min(8, x * inputGain));
                inPeak = Math.Max(inPeak, Math.Abs(x));
                if (s.HighPassEnabled) x = highPass.Run(x);
                double abs = Math.Abs(x);
                double envCoef = abs > gateEnvelope ? attackEnvelope : releaseEnvelope;
                gateEnvelope = envCoef * gateEnvelope + (1 - envCoef) * abs;
                double gateTarget = s.GateEnabled && gateEnvelope < gateThreshold ? 0 : 1;
                double gateCoef = gateTarget > gateGain ? gateAttack : gateRelease;
                gateGain = gateCoef * gateGain + (1 - gateCoef) * gateTarget;
                x *= gateGain;

                // Anti-aliasing box filter before decimated YIN analysis.
                decimateSum += x;
                if (++decimateCount >= decimation)
                {
                    detectorBuffer[detectorWrite] = (float)(decimateSum / decimation);
                    detectorWrite = (detectorWrite + 1) & 511;
                    detectorCount = Math.Min(512, detectorCount + 1);
                    decimateCount = 0; decimateSum = 0;
                    if (++analyzeCount >= AnalysisHop)
                    {
                        analyzeCount = 0;
                        AnalyzePitch(s);
                    }
                }

                pitchBuffer[pitchWrite] = (float)x;
                pitchRatio = retune * pitchRatio + (1 - retune) * targetRatio;
                grainSpan = grainSmoothing * grainSpan + (1 - grainSmoothing) * targetGrainSpan;
                pitchPhase += (1 - pitchRatio) / grainSpan;
                pitchPhase -= Math.Floor(pitchPhase);
                double phaseB = pitchPhase + 0.5;
                if (phaseB >= 1) phaseB -= 1;
                double weightA = 0.5 - 0.5 * Math.Cos(pitchPhase * 2 * Math.PI);
                double shifted = ReadPitch(pitchMinDelay + pitchPhase * grainSpan) * weightA
                    + ReadPitch(pitchMinDelay + phaseB * grainSpan) * (1 - weightA);
                pitchWrite = (pitchWrite + 1) % pitchBuffer.Length;
                double mixTarget = s.AutoTuneEnabled && s.TuneAmount > 0 ? 1 : 0;
                tuneMix += Math.Max(-1.0 / (sampleRate * 0.005), Math.Min(1.0 / (sampleRate * 0.005), mixTarget - tuneMix));
                x += (shifted - x) * tuneMix;
                x = low.Run(x);
                x = presence.Run(x);
                x = air.Run(x);

                abs = Math.Abs(x);
                envCoef = abs > compressorEnvelope ? attackEnvelope : releaseEnvelope;
                compressorEnvelope = envCoef * compressorEnvelope + (1 - envCoef) * abs;
                double levelDb = 20 * Math.Log10(Math.Max(1e-9, compressorEnvelope));
                // Soft knee is 6 dB wide around the threshold.
                double over = levelDb - s.CompressorThresholdDb;
                double reduction = 0;
                if (s.CompressorEnabled)
                {
                    if (over > 3) reduction = over * (1 - 1 / s.CompressorRatio);
                    else if (over > -3) reduction = (over + 3) * (over + 3) / 12 * (1 - 1 / s.CompressorRatio);
                }
                double compTarget = Math.Pow(10, -reduction / 20);
                envCoef = compTarget < compressorGain ? attackEnvelope : releaseEnvelope;
                compressorGain = envCoef * compressorGain + (1 - envCoef) * compTarget;
                x *= compressorGain;
                maxReduction = Math.Max(maxReduction, -20 * Math.Log10(Math.Max(1e-9, compressorGain)));
                if (s.Saturation > 0)
                    x = x * (1 - s.Saturation * 0.6) + Math.Tanh(x * saturationDrive) / saturationNorm * (s.Saturation * 0.6);

                int delayRead = delayWrite - delaySamples;
                if (delayRead < 0) delayRead += delayBuffer.Length;
                double delayed = delayBuffer[delayRead];
                delayBuffer[delayWrite] = (float)(x + delayed * s.DelayFeedback);
                delayWrite = (delayWrite + 1) % delayBuffer.Length;
                double reverberated = 0;
                for (int c = 0; c < room.Length; c++) reverberated += room[c].Run(x);
                x = (x + delayed * s.DelayMix + reverberated * 0.25 * s.ReverbMix) * outputGain;

                // Always-on safety ceiling: instantaneous attack and smooth release.
                double limitTarget = Math.Abs(x) > 0.97 ? 0.97 / Math.Abs(x) : 1;
                limiterGain = limitTarget < limiterGain ? limitTarget : limiterRelease * limiterGain + (1 - limiterRelease) * limitTarget;
                x *= limiterGain;
                if (Double.IsNaN(x) || Double.IsInfinity(x)) x = 0;
                output[i] = (float)Math.Max(-0.97, Math.Min(0.97, x));
                outPeak = Math.Max(outPeak, Math.Abs(output[i]));
            }
            InputPeak = inPeak;
            OutputPeak = outPeak;
            CompressionReductionDb = maxReduction;
        }

        private double ReadPitch(double delay)
        {
            double position = pitchWrite - delay;
            while (position < 0) position += pitchBuffer.Length;
            int a = (int)position;
            int b = a + 1;
            if (b >= pitchBuffer.Length) b = 0;
            return pitchBuffer[a] + (pitchBuffer[b] - pitchBuffer[a]) * (position - a);
        }

        private void AnalyzePitch(DspSettings s)
        {
            double detectorRate = (double)sampleRate / decimation;
            int minLag = Math.Max(2, (int)(detectorRate / 1000));
            // Keep a neighbor beyond the lowest supported period for parabolic
            // interpolation; truncating the lag biased bass notes at exactly70Hz.
            int maxLag = Math.Min(230, (int)Math.Ceiling(detectorRate / 70) + 1);
            const int comparison = AnalysisComparison;
            // Begin high-note detection as soon as its period is available instead
            // of waiting for enough history to identify the lowest possible bass.
            if (detectorCount < comparison + minLag + 2) return;
            maxLag = Math.Min(maxLag, detectorCount - comparison - 1);
            double energy = 0;
            for (int j = 0; j < comparison; j++)
            {
                double v = detectorBuffer[(detectorWrite - 1 - j) & 511];
                energy += v * v;
            }
            if (energy / comparison < 0.000005)
            {
                NoPitch();
                return;
            }
            difference[0] = 1;
            double cumulative = 0;
            for (int lag = 1; lag <= maxLag; lag++)
            {
                double sum = 0;
                for (int j = 0; j < comparison; j++)
                {
                    double d = detectorBuffer[(detectorWrite - 1 - j) & 511]
                        - detectorBuffer[(detectorWrite - 1 - j - lag) & 511];
                    sum += d * d;
                }
                cumulative += sum;
                difference[lag] = cumulative > 1e-15 ? sum * lag / cumulative : 1;
            }
            int chosen = -1;
            for (int lag = minLag; lag < maxLag; lag++)
            {
                if (difference[lag] < 0.15)
                {
                    while (lag + 1 <= maxLag && difference[lag + 1] < difference[lag]) lag++;
                    chosen = lag;
                    break;
                }
            }
            if (chosen < 0) { NoPitch(); return; }
            double period = chosen;
            if (chosen > 1 && chosen < maxLag)
            {
                double a = difference[chosen - 1], b = difference[chosen], c = difference[chosen + 1];
                double denom = a - 2 * b + c;
                if (Math.Abs(denom) > 1e-12) period += Math.Max(-0.5, Math.Min(0.5, 0.5 * (a - c) / denom));
            }
            double hz = detectorRate / period;
            double midi = 69 + 12 * Math.Log(hz / 440, 2);
            int target = NearestAllowed(midi, s.RootNote, s.Scale);
            PitchHz = hz;
            Confidence = Math.Max(0, 1 - difference[chosen]);
            TargetMidiNote = target;
            Cents = (midi - target) * 100;
            targetRatio = s.AutoTuneEnabled ? Math.Pow(2, (target - midi) * s.TuneAmount / 12) : 1;
            targetRatio = Math.Max(0.75, Math.Min(1.34, targetRatio));
            // Two periods are enough for phase-aligned taps, including low voices.
            // Longer integer multiples give no benefit for a stable fundamental
            // but used to add 12-32 ms of delay. Smooth changes keep reads continuous.
            double inputPeriod = sampleRate / hz;
            targetGrainSpan = Math.Min(pitchWindow, 2 * inputPeriod);
            unvoicedSamples = 0;
        }

        private void NoPitch()
        {
            Confidence = 0;
            unvoicedSamples += AnalysisHop * decimation;
            // Release quickly on consonants; do not transpose noise using a stale note.
            targetRatio = 1;
            if (unvoicedSamples > sampleRate / 8)
            {
                PitchHz = 0; TargetMidiNote = -1; Cents = 0;
            }
        }

        public static int NearestAllowed(double midi, int root, PitchScale scale)
        {
            int closest = (int)Math.Round(midi);
            double distance = Double.MaxValue;
            int[] notes = scale == PitchScale.Major ? major : scale == PitchScale.Minor ? minor : chromatic;
            int center = (int)Math.Round(midi);
            for (int note = center - 6; note <= center + 6; note++)
            {
                int pc = ((note - root) % 12 + 12) % 12;
                for (int j = 0; j < notes.Length; j++)
                    if (notes[j] == pc && Math.Abs(note - midi) < distance)
                    {
                        distance = Math.Abs(note - midi); closest = note;
                    }
            }
            return closest;
        }
        private static readonly int[] major = { 0, 2, 4, 5, 7, 9, 11 };
        private static readonly int[] minor = { 0, 2, 3, 5, 7, 8, 10 };
        private static readonly int[] chromatic = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };

        public void Reset()
        {
            Array.Clear(pitchBuffer, 0, pitchBuffer.Length);
            Array.Clear(detectorBuffer, 0, detectorBuffer.Length);
            Array.Clear(delayBuffer, 0, delayBuffer.Length);
            foreach (Comb comb in room) comb.Reset();
            highPass.Reset(); low.Reset(); presence.Reset(); air.Reset();
            pitchWrite = detectorWrite = detectorCount = decimateCount = analyzeCount = delayWrite = 0;
            decimateSum = pitchPhase = tuneMix = gateEnvelope = compressorEnvelope = 0;
            pitchRatio = targetRatio = gateGain = compressorGain = limiterGain = 1;
            grainSpan = targetGrainSpan = sampleRate * 0.012;
            InputPeak = OutputPeak = PitchHz = Cents = Confidence = CompressionReductionDb = 0;
            TargetMidiNote = -1; unvoicedSamples = 0;
        }

        private sealed class Comb
        {
            private readonly float[] memory;
            private int write;
            private double damp;
            public Comb(int sampleRate, double seconds) { memory = new float[(int)(sampleRate * seconds)]; }
            public double Run(double x)
            {
                double delayed = memory[write];
                damp = delayed * 0.35 + damp * 0.65;
                memory[write] = (float)(x + damp * 0.72);
                write = (write + 1) % memory.Length;
                return delayed;
            }
            public void Reset() { Array.Clear(memory, 0, memory.Length); write = 0; damp = 0; }
        }

        private sealed class Biquad
        {
            private double b0 = 1, b1, b2, a1, a2, z1, z2;
            public void Configure(int type, int sampleRate, double frequency, double gainDb, double q)
            {
                double w = 2 * Math.PI * frequency / sampleRate, c = Math.Cos(w), sn = Math.Sin(w);
                double alpha = sn / (2 * q), a = Math.Pow(10, gainDb / 40), beta = 2 * Math.Sqrt(a) * alpha;
                double x0, x1, x2, y0, y1, y2;
                if (type == 0) // high pass
                { x0 = (1 + c) / 2; x1 = -(1 + c); x2 = x0; y0 = 1 + alpha; y1 = -2 * c; y2 = 1 - alpha; }
                else if (type == 1) // low shelf
                {
                    x0 = a * ((a + 1) - (a - 1) * c + beta); x1 = 2 * a * ((a - 1) - (a + 1) * c);
                    x2 = a * ((a + 1) - (a - 1) * c - beta); y0 = (a + 1) + (a - 1) * c + beta;
                    y1 = -2 * ((a - 1) + (a + 1) * c); y2 = (a + 1) + (a - 1) * c - beta;
                }
                else if (type == 2) // peaking
                { x0 = 1 + alpha * a; x1 = -2 * c; x2 = 1 - alpha * a; y0 = 1 + alpha / a; y1 = -2 * c; y2 = 1 - alpha / a; }
                else // high shelf
                {
                    x0 = a * ((a + 1) + (a - 1) * c + beta); x1 = -2 * a * ((a - 1) + (a + 1) * c);
                    x2 = a * ((a + 1) + (a - 1) * c - beta); y0 = (a + 1) - (a - 1) * c + beta;
                    y1 = 2 * ((a - 1) - (a + 1) * c); y2 = (a + 1) - (a - 1) * c - beta;
                }
                b0 = x0 / y0; b1 = x1 / y0; b2 = x2 / y0; a1 = y1 / y0; a2 = y2 / y0;
            }
            public double Run(double x)
            {
                double y = b0 * x + z1;
                z1 = b1 * x - a1 * y + z2;
                z2 = b2 * x - a2 * y;
                if (Math.Abs(z1) < 1e-24) z1 = 0;
                if (Math.Abs(z2) < 1e-24) z2 = 0;
                return y;
            }
            public void Reset() { z1 = z2 = 0; }
        }
    }
}
