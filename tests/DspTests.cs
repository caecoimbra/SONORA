using System;
using System.Diagnostics;
using Sonora;

internal static class DspTests
{
    private static int assertions;
    private static void Assert(bool value, string message)
    {
        assertions++;
        if (!value) throw new Exception(message);
    }
    private static DspSettings Clean()
    {
        return new DspSettings { InputGainDb = 0, OutputGainDb = 0, GateEnabled = false,
            HighPassEnabled = false, CompressorEnabled = false, AutoTuneEnabled = false };
    }
    private static float[] Tone(int sr, double hz, double seconds, double level)
    {
        float[] a = new float[(int)(sr * seconds)];
        for (int i = 0; i < a.Length; i++) a[i] = (float)(level * Math.Sin(2 * Math.PI * hz * i / sr));
        return a;
    }
    private static float[] Render(VoiceProcessor dsp, float[] source, int block)
    {
        float[] a = new float[block], b = new float[block], result = new float[source.Length];
        for (int start = 0; start < source.Length; start += block)
        {
            int n = Math.Min(block, source.Length - start);
            Array.Copy(source, start, a, 0, n);
            dsp.Process(a, b, n);
            Array.Copy(b, 0, result, start, n);
        }
        return result;
    }
    private static double Rms(float[] a, int start)
    {
        double sum = 0;
        for (int i = start; i < a.Length; i++) sum += a[i] * a[i];
        return Math.Sqrt(sum / (a.Length - start));
    }
    // Coherent spectral scan around the expected note. This checks processed samples,
    // independently of the processor's detector and note/status reporting.
    private static double DominantFrequency(float[] a, int sr, double lo, double hi)
    {
        int start = a.Length - sr;
        double best = 0, frequency = 0;
        for (double hz = lo; hz <= hi; hz += 0.25)
        {
            double real = 0, imag = 0;
            double step = 2 * Math.PI * hz / sr;
            for (int i = 0; i < sr; i++)
            {
                double window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / sr);
                double x = a[start + i] * window;
                real += x * Math.Cos(step * i); imag += x * Math.Sin(step * i);
            }
            double power = real * real + imag * imag;
            if (power > best) { best = power; frequency = hz; }
        }
        return frequency;
    }

    private static double ToneProjection(float[] a, int start, int count, int sr, double hz)
    {
        double real = 0, imag = 0;
        for (int i = 0; i < count; i++)
        {
            double x = a[start + i];
            real += x * Math.Cos(2 * Math.PI * hz * i / sr);
            imag += x * Math.Sin(2 * Math.PI * hz * i / sr);
        }
        return 2 * Math.Sqrt(real * real + imag * imag) / count;
    }

    private static void Live16kChecks()
    {
        const int rate = 16000;
        foreach (double hz in new double[] { 70, 78.5, 108, 215, 430 })
        {
            DspSettings s = Clean(); s.AutoTuneEnabled = true; s.RetuneMs = 5;
            VoiceProcessor dsp = new VoiceProcessor(rate); dsp.Settings = s;
            float[] x = Tone(rate, hz, 2, 0.12);
            for (int i = 0; i < x.Length; i++)
                x[i] += (float)(0.18 * Math.Sin(2 * Math.PI * hz * 2 * i / rate) + 0.06 * Math.Sin(2 * Math.PI * hz * 3 * i / rate));
            float[] y = new float[x.Length], a = new float[16], b = new float[16];
            double first = -1;
            for (int n = 0; n < x.Length; n += a.Length)
            {
                Array.Copy(x, n, a, 0, a.Length); dsp.Process(a, b, a.Length); Array.Copy(b, 0, y, n, b.Length);
                if (first < 0 && Math.Abs(dsp.PitchHz - hz) < 1) first = (n + a.Length) * 1000.0 / rate;
            }
            int note = VoiceProcessor.NearestAllowed(69 + 12 * Math.Log(hz / 440, 2), 0, PitchScale.Chromatic);
            double target = 440 * Math.Pow(2, (note - 69) / 12.0);
            double corrected = DominantFrequency(y, rate, target - 2, target + 2);
            double fundamental = ToneProjection(y, rate, rate, rate, target);
            double second = ToneProjection(y, rate, rate, rate, target * 2);
            Console.WriteLine("16k: {0:F1} Hz => {1:F2} Hz; target {2:F2}; first note {3:F1} ms; DSP delay bound {4:F2} ms; H2/H1 {5:F2}",
                hz, corrected, target, first, dsp.LatencySamples * 1000.0 / rate, second / fundamental);
            Assert(Math.Abs(corrected - target) < 1, "16k correction for harmonic-rich " + hz);
            Assert(first > 0 && first <= 45, "16k note acquisition " + hz);
            Assert(second / fundamental > 0.9 && second / fundamental < 2.1, "Preserve sustained harmonic balance at 16k " + hz);
            Assert(dsp.LatencySamples * 1000.0 / rate < 29.1, "Adaptive pitch window retains bass below 29.1 ms at16k");
            if (hz >= 200) Assert(dsp.LatencySamples * 1000.0 / rate < 10, "Short live-vocal window above200Hz at16k");
        }
        VoiceProcessor impulseDsp = new VoiceProcessor(rate);
        DspSettings impulseSettings = Clean(); impulseSettings.AutoTuneEnabled = true; impulseDsp.Settings = impulseSettings;
        Render(impulseDsp, new float[rate / 4], 16);
        float[] impulse = new float[rate / 10]; impulse[0] = 0.1f;
        float[] response = Render(impulseDsp, impulse, 16);
        int peak = 0;
        for (int i = 1; i < response.Length; i++) if (Math.Abs(response[i]) > Math.Abs(response[peak])) peak = i;
        Console.WriteLine("16k: isolated pulse delay after silence = {0:F2} ms (not device round trip)", peak * 1000.0 / rate);
        Assert(response[peak] > 0.04, "Autotune passes an isolated transient");
        Assert(peak * 1000.0 / rate < 7, "Unvoiced transient delay remains under7ms at16k");

        CheckNoteChange16k(108, 215, 220);
        CheckNoteChange16k(215, 78.5, 77.7817459);
    }

    private static void CheckNoteChange16k(double fromHz, double toHz, double expectedHz)
    {
        const int rate = 16000;
        VoiceProcessor changeDsp = new VoiceProcessor(rate);
        DspSettings changeSettings = Clean(); changeSettings.AutoTuneEnabled = true; changeSettings.RetuneMs = 5; changeDsp.Settings = changeSettings;
        float[] changedInput = new float[rate * 2], changedOutput = new float[rate * 2];
        double phase = 0;
        for (int i = 0; i < changedInput.Length; i++)
        {
            double hz = i < rate / 2 ? fromHz : toHz;
            changedInput[i] = (float)(0.12 * Math.Sin(phase) + 0.18 * Math.Sin(phase * 2) + 0.06 * Math.Sin(phase * 3));
            phase += 2 * Math.PI * hz / rate;
        }
        float[] ca = new float[16], cb = new float[16]; double reacquire = -1;
        for (int n = 0; n < changedInput.Length; n += 16)
        {
            Array.Copy(changedInput, n, ca, 0, 16); changeDsp.Process(ca, cb, 16); Array.Copy(cb, 0, changedOutput, n, 16);
            if (n >= rate / 2 && reacquire < 0 && Math.Abs(changeDsp.PitchHz - toHz) < 1)
                reacquire = (n + 16 - rate / 2) * 1000.0 / rate;
        }
        double finalFrequency = DominantFrequency(changedOutput, rate, expectedHz - 3, expectedHz + 3);
        double jump = 0;
        for (int i = rate / 2; i < rate / 2 + rate / 4; i++) jump = Math.Max(jump, Math.Abs(changedOutput[i] - changedOutput[i - 1]));
        Console.WriteLine("16k: {0:F1}->{1:F1} Hz transition, reacquire {2:F1} ms; settled output {3:F2} Hz; max adjacent jump {4:F4}", fromHz, toHz, reacquire, finalFrequency, jump);
        Assert(reacquire > 0 && reacquire <= 40, "Track note transition at16k");
        Assert(Math.Abs(finalFrequency - expectedHz) < 1, "Tune settles after note transition at16k");
        Assert(jump < 0.12, "No large discontinuity at a voiced octave transition");
    }
    public static int Main()
    {
        try
        {
            int sr = 48000;
            VoiceProcessor dsp = new VoiceProcessor(sr);
            DspSettings s = Clean(); dsp.Settings = s;
            float[] input = Tone(sr, 440, 1, 0.2), output = Render(dsp, input, 127);
            double maxError = 0;
            for (int i = 0; i < input.Length; i++) maxError = Math.Max(maxError, Math.Abs(input[i] - output[i]));
            Assert(maxError < 0.000001, "Clean channel must preserve samples without delay");
            Assert(dsp.LatencySamples == 0, "Bypass latency must be zero");
            Assert(Math.Abs(dsp.PitchHz - 440) < 1, "Detect A4 from clean input");
            Assert(dsp.TargetMidiNote == 69 && dsp.Confidence > 0.95, "A4 target/confidence");

            // Settings assignment/getter must isolate the DSP from future UI mutations.
            s.OutputGainDb = -20;
            DspSettings copy = dsp.Settings; copy.OutputGainDb = -30;
            Assert(dsp.Settings.OutputGainDb == 0, "Settings snapshots are isolated");

            Assert(VoiceProcessor.NearestAllowed(61, 0, PitchScale.Major) != 61, "C major excludes C sharp");
            Assert(VoiceProcessor.NearestAllowed(63, 0, PitchScale.Minor) == 63, "C minor includes E flat");
            Assert(VoiceProcessor.NearestAllowed(70, 2, PitchScale.Major) == 69, "D major excludes B flat");

            dsp.Reset(); s = Clean(); s.AutoTuneEnabled = true; s.RetuneMs = 5; dsp.Settings = s;
            input = Tone(sr, 430, 3, 0.25);
            output = Render(dsp, input, 256);
            double corrected = DominantFrequency(output, sr, 424, 446);
            Console.WriteLine("Pitch input 430.00 Hz => processed {0:F2} Hz, target 440 Hz", corrected);
            Assert(Math.Abs(corrected - 440) < 1.5, "Autotune must shift the real input toward 440 Hz");
            Assert(dsp.LatencySamples > 0 && dsp.LatencySamples < sr / 30, "Pitch delay budget <34 ms");
            Assert(Rms(output, sr) > 0.04, "Autotune must preserve a useful signal");

            dsp.Reset(); s.TuneAmount = 0; dsp.Settings = s;
            input = Tone(sr, 430, 0.5, 0.2); output = Render(dsp, input, 256);
            maxError = 0;
            for (int i = 0; i < input.Length; i++) maxError = Math.Max(maxError, Math.Abs(input[i] - output[i]));
            Assert(maxError < 0.000001 && dsp.LatencySamples == 0, "Zero tune amount is an immediate dry path");

            dsp.Reset(); s = Clean(); s.AutoTuneEnabled = true; s.RetuneMs = 5; dsp.Settings = s;
            input = Tone(sr, 215, 3, 0.12);
            for (int i = 0; i < input.Length; i++)
                input[i] += (float)(0.2 * Math.Sin(2 * Math.PI * 430 * i / sr) + 0.1 * Math.Sin(2 * Math.PI * 645 * i / sr));
            output = Render(dsp, input, 256);
            corrected = DominantFrequency(output, sr, 212, 225);
            Console.WriteLine("Harmonic-rich input fundamental 215 Hz => {0:F2} Hz, detected {1:F2} Hz", corrected, dsp.PitchHz);
            Assert(Math.Abs(dsp.PitchHz - 215) < 1 && Math.Abs(corrected - 220) < 1,
                "Detect and correct fundamental despite a stronger second harmonic");

            dsp.Reset(); s = Clean(); s.AutoTuneEnabled = true; s.Scale = PitchScale.Major; s.RootNote = 0; s.RetuneMs = 5; dsp.Settings = s;
            input = Tone(sr, 280, 3, 0.25); output = Render(dsp, input, 384);
            corrected = DominantFrequency(output, sr, 255, 300);
            Console.WriteLine("C-major correction 280.00 Hz => {0:F2} Hz (C# excluded)", corrected);
            Assert(Math.Abs(corrected - 293.665) < 2, "Scale correction should choose D4 for 280 Hz in C major");

            dsp.Reset(); s = Clean(); s.GateEnabled = true; s.GateThresholdDb = -40; dsp.Settings = s;
            output = Render(dsp, Tone(sr, 300, 1, 0.001), 256);
            Assert(Rms(output, sr / 2) < 0.00001, "Gate attenuates low-level signal");

            dsp.Reset(); s = Clean(); s.HighPassEnabled = true; s.HighPassHz = 100; dsp.Settings = s;
            output = Render(dsp, Tone(sr, 25, 1, 0.2), 256);
            Assert(Rms(output, sr / 2) < 0.02, "Highpass rejects rumble");

            dsp.Reset(); s = Clean(); s.CompressorEnabled = true; s.CompressorThresholdDb = -24; s.CompressorRatio = 6; dsp.Settings = s;
            output = Render(dsp, Tone(sr, 300, 1, 0.6), 256);
            Assert(Rms(output, sr / 2) < 0.14 && dsp.CompressionReductionDb > 8, "Compressor controls vocal level");

            dsp.Reset(); s = Clean(); s.DelayMix = 0.5; s.DelayMs = 100; s.DelayFeedback = 0; dsp.Settings = s;
            input = new float[sr / 2]; input[0] = 0.5f; output = Render(dsp, input, 128);
            Assert(Math.Abs(output[0] - 0.5) < 0.001, "Delay retains direct signal");
            Assert(Math.Abs(output[sr / 10] - 0.25) < 0.001, "Delay echo at configured 100 ms");

            dsp.Reset(); s = Clean(); s.ReverbMix = 0.5; dsp.Settings = s;
            output = Render(dsp, input, 256);
            Assert(Rms(output, sr / 40) > 0.0001, "Reverb has a real tail");

            // Extreme values and invalid samples must never reach the device as NaN or clipping.
            dsp.Reset(); s = Clean(); s.InputGainDb = 24; s.OutputGainDb = 6; s.LowDb = 12; s.PresenceDb = 12;
            s.AirDb = 12; s.DelayMix = 0.7; s.DelayFeedback = 0.8; s.ReverbMix = 0.65; s.Saturation = 1;
            dsp.Settings = s;
            input = Tone(sr, 200, 2, 1); input[42] = Single.NaN; input[43] = Single.PositiveInfinity;
            output = Render(dsp, input, 256);
            for (int i = 0; i < output.Length; i++)
                if (Single.IsNaN(output[i]) || Single.IsInfinity(output[i]) || Math.Abs(output[i]) > 0.97001)
                    throw new Exception("Safety ceiling / finite output at sample " + i);
            assertions++;

            dsp.Reset(); s = Clean(); dsp.Settings = s;
            output = Render(dsp, new float[sr], 256);
            Assert(Rms(output, 0) == 0 && dsp.PitchHz == 0, "Reset clears tails and pitch state");

            Random random = new Random(17);
            for (int i = 0; i < input.Length; i++) input[i] = (float)((random.NextDouble() * 2 - 1) * 0.1);
            Render(dsp, input, 256);
            Assert(dsp.Confidence == 0 && dsp.PitchHz == 0, "Unvoiced noise must not become a confident note");

            foreach (int rate in new int[] { 16000, 44100, 96000, 192000 })
            {
                dsp = new VoiceProcessor(rate); dsp.Settings = Clean();
                Render(dsp, Tone(rate, 220, 0.3, 0.2), 256);
                Assert(Math.Abs(dsp.PitchHz - 220) < 1.5, "Pitch detector at sample rate " + rate);
            }
            Live16kChecks();
            Stopwatch clock = Stopwatch.StartNew();
            dsp = new VoiceProcessor(sr); s = new DspSettings(); s.AutoTuneEnabled = true; s.ReverbMix = 0.3; s.DelayMix = 0.2; dsp.Settings = s;
            Render(dsp, Tone(sr, 220, 5, 0.2), 256); clock.Stop();
            Console.WriteLine("Full DSP: 5 s of audio in {0:F3} s ({1:F1}% of real time)", clock.Elapsed.TotalSeconds, clock.Elapsed.TotalSeconds / 5 * 100);
            Assert(clock.Elapsed.TotalSeconds < 5, "DSP must sustain real time on this machine");
            Console.WriteLine("PASS: {0} DSP assertions", assertions);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex.Message); return 1; }
    }
}
