using System;
using System.IO;
using System.Text;
using NAudio.Wave;
using Sonora;

internal static class EngineTests
{
    static int passed, failed;
    static void Test(string name, Action body)
    {
        try { body(); Console.WriteLine("PASS " + name); passed++; }
        catch (Exception e) { Console.WriteLine("FAIL " + name + ": " + e.Message); failed++; }
    }
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Near(float actual, float expected, float tolerance)
    { Check(Math.Abs(actual - expected) <= tolerance, actual + " != " + expected); }
    static byte[] Pcm(int bits, params int[] samples)
    {
        byte[] bytes = new byte[samples.Length * bits / 8];
        for (int i = 0; i < samples.Length; i++)
            for (int b = 0; b < bits / 8; b++) bytes[i * bits / 8 + b] = (byte)(samples[i] >> (b * 8));
        return bytes;
    }
    public static int Main()
    {
        Test("PCM16 selects channel without averaging", delegate {
            float[] output = new float[3];
            AudioConvert.DecodeChannel(Pcm(16, -32768, 8192, 32767, -16384, 0, 0), 3,
                new WaveFormat(48000, 16, 2), 1, output);
            Near(output[0], 0.25f, 0.00001f); Near(output[1], -0.5f, 0.00001f); Near(output[2], 0, 0);
        });
        Test("PCM24 sign extension and full scale", delegate {
            float[] output = new float[3];
            AudioConvert.DecodeChannel(Pcm(24, -8388608, 8388607, -4194304), 3, new WaveFormat(44100, 24, 1), 0, output);
            Near(output[0], -1, 0); Near(output[1], 1, 0.000001f); Near(output[2], -0.5f, 0);
        });
        Test("PCM32 signed full scale", delegate {
            float[] output = new float[3];
            AudioConvert.DecodeChannel(Pcm(32, int.MinValue, int.MaxValue, 1073741824), 3,
                new WaveFormat(48000, 32, 1), 0, output);
            Near(output[0], -1, 0); Near(output[1], 1, 0.000001f); Near(output[2], 0.5f, 0);
        });
        Test("Float input sanitizes non-finite values", delegate {
            float[] source = { 0.25f, float.NaN, float.PositiveInfinity, -0.5f };
            byte[] bytes = new byte[source.Length * 4]; Buffer.BlockCopy(source, 0, bytes, 0, bytes.Length);
            float[] output = new float[source.Length];
            AudioConvert.DecodeChannel(bytes, output.Length, WaveFormat.CreateIeeeFloatWaveFormat(48000, 1), 0, output);
            Near(output[0], 0.25f, 0); Near(output[1], 0, 0); Near(output[2], 0, 0); Near(output[3], -0.5f, 0);
        });
        Test("Output adapter PCM24 clips and duplicates mono", delegate {
            var provider = new ArrayProvider(new float[] { 2, -2, 0.25f });
            var adapter = new OutputAdapter(provider, new WaveFormat(48000, 24, 2));
            byte[] bytes = new byte[22]; bytes[0] = 123;
            Check(adapter.Read(bytes, 2, 18) == 18, "wrong returned byte count");
            Check(bytes[0] == 123 && bytes[1] == 0 && bytes[20] == 0, "overwrote outside requested span");
            byte[] aligned = new byte[18]; Buffer.BlockCopy(bytes, 2, aligned, 0, 18);
            float[] left = new float[3], right = new float[3];
            AudioConvert.DecodeChannel(aligned, 3, adapter.WaveFormat, 0, left);
            AudioConvert.DecodeChannel(aligned, 3, adapter.WaveFormat, 1, right);
            Near(left[0], 1, 0.00001f); Near(left[1], -1, 0.00001f); Near(left[2], 0.25f, 0.00001f);
            for (int i = 0; i < 3; i++) Near(left[i], right[i], 0);
        });
        Test("Output adapter float clips and sanitizes", delegate {
            var adapter = new OutputAdapter(new ArrayProvider(new float[] { 2, -2, float.NaN }),
                WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
            byte[] bytes = new byte[24]; adapter.Read(bytes, 0, bytes.Length);
            float[] output = new float[6]; Buffer.BlockCopy(bytes, 0, output, 0, bytes.Length);
            Check(!float.IsNaN(output[4]), "NaN reached audio endpoint");
            Check(output[0] <= 1 && output[0] >= 0.99, "positive float not clipped");
            Near(output[2], -1, 0.00001f); Near(output[4], 0, 0);
        });
        Test("Monitor mute drains queue and does not modify DSP source", delegate {
            using (var engine = new AudioEngine())
            {
                engine.Monitoring = false;
                var queue = new MonitorQueue(engine, 48000, 10);
                float[] signal = new float[480], output = new float[480];
                for (int i = 0; i < signal.Length; i++) signal[i] = 0.4f;
                queue.Write(signal, signal.Length); queue.Read(output, 0, output.Length);
                Check(queue.Count == 0, "muted monitor retains old audio");
                Near(output[0], 0, 0); Near(signal[0], 0.4f, 0);
                engine.Monitoring = true; engine.MonitorLevel = 0.5f;
                queue.Write(signal, signal.Length); queue.Read(output, 0, output.Length);
                Check(output[0] > 0 && output[0] < 0.02f, "monitor enabled with a discontinuity");
                Near(output[output.Length - 1], 0.2f, 0.008f);
            }
        });
        Test("Negotiated short render buffer does not force an extra 10 ms", delegate {
            using (var engine = new AudioEngine())
            {
                engine.Monitoring = true; engine.MonitorLevel = 1;
                var queue = new MonitorQueue(engine, 48000, 10);
                queue.SetPlaybackBufferFrames(128);
                float[] signal = new float[128], output = new float[128];
                for (int i = 0; i < signal.Length; i++) signal[i] = 0.5f;
                queue.Write(signal, signal.Length); queue.Read(output, 0, output.Length);
                Check(output[127] > 0, "short negotiated buffer waited for requested 10 ms");
                Check(queue.Count == 0, "unnecessary queue reserve before any glitch");
                queue.Read(output, 0, output.Length);
                Check(queue.Dropouts == 1, "real underrun not reported");
                queue.Write(signal, signal.Length); queue.Read(output, 0, output.Length);
                Check(output[127] == 0 && queue.Count == 128, "underrun did not add bounded safety reserve");
                queue.Write(signal, signal.Length); queue.Read(output, 0, output.Length);
                Check(output[127] > 0 && queue.Count <= 128, "queue failed to resume after priming");
            }
        });
        Test("Monitor queue bounds drift and reports underflow", delegate {
            using (var engine = new AudioEngine())
            {
                var queue = new MonitorQueue(engine, 48000, 10);
                float[] signal = new float[480], output = new float[480];
                for (int i = 0; i < 100; i++) queue.Write(signal, signal.Length);
                Check(queue.Count <= 2400, "unbounded latency growth"); Check(queue.Dropouts > 0, "overflow was invisible");
                int previous = queue.Dropouts;
                while (queue.Count > 0) queue.Read(output, 0, output.Length);
                queue.Read(output, 0, output.Length);
                Check(queue.Dropouts > previous, "underflow was invisible");
            }
        });
        Test("Recorder drains queued blocks and writes distinct 24-bit WAV takes", delegate {
            string folder = Path.Combine("tests", "output", "engine-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(folder);
            string stem = Path.Combine(folder, "synthetic");
            float[] dry = new float[480], wet = new float[480];
            for (int i = 0; i < dry.Length; i++) { dry[i] = 0.25f; wet[i] = -0.5f; }
            var recorder = new SessionRecorder(stem, 48000);
            for (int i = 0; i < 40; i++) Check(recorder.Enqueue(dry, wet, dry.Length), "queue rejected short take");
            recorder.Dispose();
            Check(recorder.Failure == null, "writer failed"); Check(recorder.Frames == 19200, "lost frames during stop");
            ValidateWav(stem + "_DRY.wav", 19200, 0.25f);
            ValidateWav(stem + "_FX.wav", 19200, -0.5f);
        });
        Test("Odd-length PCM24 recording has RIFF padding", delegate {
            string folder = Path.Combine("tests", "output", "odd-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "one-sample.wav");
            using (var writer = new Pcm24Writer(path, 48000)) writer.Write(new float[] { 0.25f }, 1);
            ValidateWav(path, 1, 0.25f);
        });
        Test("PCM24 odd-length data has RIFF padding without adding a sample", delegate {
            string path = Path.Combine("tests", "output", "odd-" + Guid.NewGuid().ToString("N") + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var writer = new Pcm24Writer(path, 48000)) writer.Write(new float[] { 0.25f }, 1);
            byte[] data = File.ReadAllBytes(path);
            Check(data.Length == 48, "missing padding byte");
            Check(BitConverter.ToUInt32(data, 4) == 40, "RIFF size excludes padding");
            Check(BitConverter.ToUInt32(data, 40) == 3, "padding counted as sample data");
        });
        Test("A delayed failure cannot stop a newer audio session", delegate {
            using (var engine = new AudioEngine())
            {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                // Simulate an already restarted session without opening hardware.
                typeof(AudioEngine).GetField("sessionId", flags).SetValue(engine, 2L);
                typeof(AudioEngine).GetProperty("IsRunning").GetSetMethod(true).Invoke(engine, new object[] { true });
                int errors = 0;
                engine.Error += message => errors++;
                engine.StopFailedSession(1, "old failure");
                Check(engine.IsRunning && errors == 0, "old error stopped the new stream");
                engine.StopFailedSession(2, "current failure");
                Check(!engine.IsRunning && errors == 1, "current error was not handled");
            }
        });
        Console.WriteLine("Engine tests: " + passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }
    static void ValidateWav(string path, int frames, float firstSample)
    {
        byte[] data = File.ReadAllBytes(path);
        Check(Encoding.ASCII.GetString(data, 0, 4) == "RIFF" && Encoding.ASCII.GetString(data, 8, 4) == "WAVE", "invalid RIFF magic");
        Check(BitConverter.ToUInt32(data, 4) == data.Length - 8, "invalid RIFF length");
        Check(BitConverter.ToInt16(data, 20) == 1, "not PCM");
        Check(BitConverter.ToInt16(data, 22) == 1, "not mono");
        Check(BitConverter.ToInt32(data, 24) == 48000 && BitConverter.ToInt16(data, 34) == 24, "wrong format");
        Check(BitConverter.ToUInt32(data, 40) == frames * 3 && data.Length == 44 + frames * 3 + (frames * 3 % 2), "wrong data length or padding");
        float[] decoded = new float[1]; byte[] sample = { data[44], data[45], data[46] };
        AudioConvert.DecodeChannel(sample, 1, new WaveFormat(48000, 24, 1), 0, decoded); Near(decoded[0], firstSample, 0.000001f);
    }
    sealed class ArrayProvider : ISampleProvider
    {
        readonly float[] samples; int position;
        public ArrayProvider(float[] samples) { this.samples = samples; }
        public WaveFormat WaveFormat { get { return WaveFormat.CreateIeeeFloatWaveFormat(48000, 1); } }
        public int Read(float[] buffer, int offset, int count)
        {
            int available = Math.Min(count, samples.Length - position);
            Array.Copy(samples, position, buffer, offset, available); position += available;
            Array.Clear(buffer, offset + available, count - available); return count;
        }
    }
}
