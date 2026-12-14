using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Reflection;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Sonora
{
    public sealed class AudioDevice
    {
        public string Id, Name;
        public override string ToString() { return Name; }
    }

    // Capture -> DSP -> recorder, with a separate, bounded monitor queue.
    // Muting monitoring never changes the recorded signal.
    public sealed class AudioEngine : IDisposable
    {
        WasapiCapture capture;
        WasapiOut playback;
        MMDeviceEnumerator enumerator;
        MMDevice inputDevice, outputDevice;
        MonitorQueue monitorQueue;
        SessionRecorder recorder;
        readonly object recordingLock = new object();
        readonly object lifecycleLock = new object();
        WaveFormat captureFormat;
        volatile DspSettings settings = new DspSettings();
        DspSettings appliedSettings;
        float[] input = new float[16384], processed = new float[16384];
        int inputChannel;
        volatile bool stopping;
        int failureScheduled;
        long sessionId;
        public long SessionId { get { return Interlocked.Read(ref sessionId); } }
        long capturePackets, capturedFrames;
        public long CapturePackets { get { return Interlocked.Read(ref capturePackets); } }
        public long CapturedFrames { get { return Interlocked.Read(ref capturedFrames); } }
        public event Action<string> Error;
        public bool IsRunning { get; private set; }
        public bool Monitoring { get; set; }
        public float MonitorLevel { get; set; }
        public DspSettings Settings { get { return settings; } set { if (value != null) settings = value; } }
        public VoiceProcessor Processor { get; private set; }
        public int SampleRate { get; private set; }
        public int CaptureChannels { get; private set; }
        public int RequestedLatencyMs { get; private set; }
        public double CaptureBufferMs { get; private set; }
        public double PlaybackBufferMs { get; private set; }
        // Negotiated buffers are driver allocations, not an end-to-end latency measurement.
        // NAudio 1.10 keeps the active clients private; diagnostics are best-effort and -1 means unknown.
        public double NegotiatedPlaybackBufferMs { get; private set; }
        public double CaptureAllocatedBufferMs { get; private set; }
        public double OutputStreamLatencyMs { get; private set; }
        public bool OutputExclusive { get; private set; }
        public string StartupNotice { get; private set; }
        public int QueueSamples { get { return monitorQueue == null ? 0 : monitorQueue.Count; } }
        public int Dropouts { get { return monitorQueue == null ? 0 : monitorQueue.Dropouts; } }
        public double ProcessingMs { get; private set; }
        public bool IsRecording { get { lock (recordingLock) return recorder != null; } }
        public long RecordedFrames { get { lock (recordingLock) return recorder == null ? lastFrames : recorder.Frames; } }
        long lastFrames;
        public string RecordingFolder { get; private set; }
        public string LastRecording { get; private set; }

        public AudioEngine() { MonitorLevel = 0.65f; SampleRate = 48000; }
        public static List<AudioDevice> GetInputs() { return Devices(DataFlow.Capture); }
        public static List<AudioDevice> GetOutputs() { return Devices(DataFlow.Render); }
        static List<AudioDevice> Devices(DataFlow flow)
        {
            var result = new List<AudioDevice>();
            using (var e = new MMDeviceEnumerator())
            {
                string defaultId = null;
                try { using (var d = e.GetDefaultAudioEndpoint(flow, Role.Multimedia)) defaultId = d.ID; } catch { }
                foreach (var d in e.EnumerateAudioEndPoints(flow, DeviceState.Active))
                {
                    using (d)
                    {
                        var item = new AudioDevice { Id = d.ID, Name = d.FriendlyName };
                        if (d.ID == defaultId) result.Insert(0, item); else result.Add(item);
                    }
                }
            }
            return result;
        }

        public void Start(string inputId, string outputId, int requestedLatencyMs, bool exclusive, int channel)
        {
            lock (lifecycleLock)
            {
            if (IsRunning) return;
            Interlocked.Increment(ref sessionId);
            stopping = false;
            failureScheduled = 0;
            Interlocked.Exchange(ref capturePackets, 0);
            Interlocked.Exchange(ref capturedFrames, 0);
            StartupNotice = null;
            NegotiatedPlaybackBufferMs = CaptureAllocatedBufferMs = OutputStreamLatencyMs = -1;
            try
            {
                RequestedLatencyMs = Math.Max(1, Math.Min(100, requestedLatencyMs));
                enumerator = new MMDeviceEnumerator();
                inputDevice = enumerator.GetDevice(inputId);
                outputDevice = enumerator.GetDevice(outputId);
                capture = new WasapiCapture(inputDevice, true, RequestedLatencyMs);
                var format = capture.WaveFormat;
                captureFormat = format;
                SampleRate = format.SampleRate;
                CaptureChannels = format.Channels;
                if (channel < 0 || channel >= CaptureChannels)
                    throw new InvalidOperationException("O microfone tem " + CaptureChannels + " canal(is). Selecione o canal 1.");
                inputChannel = channel;
                Processor = new VoiceProcessor(SampleRate);
                appliedSettings = null;
                monitorQueue = new MonitorQueue(this, SampleRate, RequestedLatencyMs);
                WaveFormat outFormat;
                using (var client = outputDevice.AudioClient) outFormat = client.MixFormat;
                ISampleProvider provider = monitorQueue;
                if (outFormat.SampleRate != SampleRate)
                    provider = new WdlResamplingSampleProvider(provider, outFormat.SampleRate);
                OutputExclusive = exclusive;
                try { InitializePlayback(provider, outFormat, exclusive); }
                catch (Exception exclusiveError)
                {
                    if (!exclusive) throw;
                    // Exclusive support varies by device/driver. Keep the session usable,
                    // but expose the actual mode instead of silently claiming exclusive audio.
                    if (playback != null) { playback.Dispose(); playback = null; }
                    OutputExclusive = false;
                    InitializePlayback(provider, outFormat, false);
                    StartupNotice = "Saída exclusiva indisponível; usando WASAPI compartilhado. " + exclusiveError.Message;
                }
                PlaybackBufferMs = RequestedLatencyMs;
                ReadPlaybackDiagnostics();
                if (NegotiatedPlaybackBufferMs > 0)
                    monitorQueue.SetPlaybackBufferFrames((int)Math.Ceiling(NegotiatedPlaybackBufferMs * SampleRate / 1000));
                CaptureBufferMs = 0;
                capture.DataAvailable += OnData;
                capture.RecordingStopped += OnCaptureStopped;
                playback.PlaybackStopped += OnPlaybackStopped;
                IsRunning = true;
                playback.Play();
                capture.StartRecording();
                ReadCaptureDiagnostics();
            }
            catch
            {
                Stop();
                throw;
            }
            }
        }

        void InitializePlayback(ISampleProvider provider, WaveFormat format, bool exclusive)
        {
            playback = new WasapiOut(outputDevice, exclusive ? AudioClientShareMode.Exclusive : AudioClientShareMode.Shared,
                true, RequestedLatencyMs);
            playback.Init(new OutputAdapter(provider, format));
        }
        static AudioClient ActiveClient(object owner)
        {
            var field = owner.GetType().GetField("audioClient", BindingFlags.Instance | BindingFlags.NonPublic);
            return field == null ? null : field.GetValue(owner) as AudioClient;
        }
        void ReadPlaybackDiagnostics()
        {
            try
            {
                var client = ActiveClient(playback);
                if (client == null) return;
                NegotiatedPlaybackBufferMs = client.BufferSize * 1000.0 / playback.OutputWaveFormat.SampleRate;
                long streamLatency = client.StreamLatency;
                if (streamLatency > 0) OutputStreamLatencyMs = streamLatency / 10000.0;
            }
            catch { /* Older drivers can omit diagnostics; audio still works. */ }
        }
        void ReadCaptureDiagnostics()
        {
            try
            {
                var client = ActiveClient(capture);
                if (client != null) CaptureAllocatedBufferMs = client.BufferSize * 1000.0 / SampleRate;
            }
            catch { }
        }

        void OnCaptureStopped(object sender, StoppedEventArgs e)
        {
            if (!stopping && Object.ReferenceEquals(sender, capture)) FailStream(e.Exception == null ? "A captura foi interrompida. Reinicie o áudio." : "Captura: " + e.Exception.Message);
        }
        void OnPlaybackStopped(object sender, StoppedEventArgs e)
        {
            if (!stopping && Object.ReferenceEquals(sender, playback)) FailStream(e.Exception == null ? "A saída foi interrompida. Reinicie o áudio." : "Saída: " + e.Exception.Message);
        }
        void FailStream(string message)
        {
            if (Interlocked.CompareExchange(ref failureScheduled, 1, 0) != 0) return;
            long failedSession = SessionId;
            stopping = true;
            // WASAPI Dispose joins its worker. Never call it from that worker's audio callback.
            ThreadPool.QueueUserWorkItem(delegate { StopFailedSession(failedSession, message); });
        }
        internal void StopFailedSession(long failedSession, string message)
        {
            lock (lifecycleLock)
            {
                if (SessionId != failedSession) return;
                Stop();
                ReportError(message);
            }
        }
        void ReportError(string message)
        {
            var handler = Error;
            if (handler != null) handler(message);
        }

        void OnData(object sender, WaveInEventArgs args)
        {
            if (stopping) return;
            try
            {
                var clock = Stopwatch.StartNew();
                var format = captureFormat;
                int frames = args.BytesRecorded / format.BlockAlign;
                if (frames == 0) return;
                if (frames > input.Length) { input = new float[frames]; processed = new float[frames]; }
                AudioConvert.DecodeChannel(args.Buffer, frames, format, inputChannel, input);
                CaptureBufferMs = frames * 1000.0 / SampleRate;
                var snapshot = settings;
                if (!Object.ReferenceEquals(appliedSettings, snapshot))
                {
                    Processor.Settings = snapshot;
                    appliedSettings = snapshot;
                }
                Processor.Process(input, processed, frames);
                Interlocked.Increment(ref capturePackets);
                Interlocked.Add(ref capturedFrames, frames);
                ProcessingMs = clock.Elapsed.TotalMilliseconds;
                lock (recordingLock)
                {
                    if (recorder != null && !recorder.Enqueue(input, processed, frames))
                    {
                        // Never silently discard part of a take. Finalize the valid prefix.
                        var failed = recorder;
                        recorder = null;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            failed.Dispose();
                            lock (recordingLock)
                                if (recorder == null && LastRecording == failed.WetPath) lastFrames = failed.Frames;
                            ReportError(failed.Failure == null
                                ? "Gravação interrompida: o disco não acompanhou a captura. O trecho válido foi salvo."
                                : "Gravação interrompida: " + failed.Failure.Message);
                        });
                    }
                }
                monitorQueue.Write(processed, frames);
            }
            catch (Exception e)
            {
                FailStream("Processamento interrompido: " + e.Message);
            }
        }

        public void StartRecording(string folder)
        {
            if (!IsRunning) throw new InvalidOperationException("Ligue o áudio antes de gravar.");
            lock (recordingLock)
            {
                if (recorder != null) return;
                Directory.CreateDirectory(folder);
                RecordingFolder = folder;
                var name = "SONORA_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss_fff");
                recorder = new SessionRecorder(Path.Combine(folder, name), SampleRate);
                LastRecording = recorder.WetPath;
                lastFrames = 0;
            }
        }
        public void StopRecording()
        {
            SessionRecorder completed;
            lock (recordingLock) { completed = recorder; recorder = null; }
            if (completed == null) return;
            completed.Dispose();
            lastFrames = completed.Frames;
            if (completed.Failure != null) ReportError("Falha ao salvar WAV: " + completed.Failure.Message);
        }

        public void Stop()
        {
            lock (lifecycleLock)
            {
            stopping = true;
            IsRunning = false;
            if (capture != null)
            {
                capture.DataAvailable -= OnData;
                capture.RecordingStopped -= OnCaptureStopped;
                try { capture.StopRecording(); } catch { }
                try { capture.Dispose(); } catch { }
                capture = null;
            }
            if (playback != null)
            {
                playback.PlaybackStopped -= OnPlaybackStopped;
                try { playback.Stop(); } catch { }
                try { playback.Dispose(); } catch { }
                playback = null;
            }
            StopRecording();
            if (inputDevice != null) { inputDevice.Dispose(); inputDevice = null; }
            if (outputDevice != null) { outputDevice.Dispose(); outputDevice = null; }
            if (enumerator != null) { enumerator.Dispose(); enumerator = null; }
            }
        }
        public void Dispose() { Stop(); }
    }

    internal sealed class MonitorQueue : ISampleProvider
    {
        readonly AudioEngine engine;
        readonly float[] ring;
        int target, maximum, reserve;
        readonly int sampleRate;
        readonly float smoothing;
        float currentVolume;
        readonly object sync = new object();
        int read, write, count;
        bool primed;
        public int Dropouts { get; private set; }
        public int Count { get { lock (sync) return count; } }
        public WaveFormat WaveFormat { get; private set; }
        public MonitorQueue(AudioEngine engine, int rate, int latencyMs)
        {
            this.engine = engine;
            sampleRate = rate;
            ring = new float[rate * 2];
            smoothing = (float)(1 - Math.Exp(-1.0 / (rate * 0.003)));
            SetPlaybackBufferFrames(rate * Math.Max(1, latencyMs) / 1000);
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 1);
        }
        public void SetPlaybackBufferFrames(int frames)
        {
            lock (sync)
            {
                // One render buffer is sufficient to begin. The old fixed requested
                // duration could add unnecessary delay when a driver chose a smaller buffer.
                target = Math.Max(1, Math.Min(ring.Length / 4, frames));
                maximum = Math.Min(ring.Length, Math.Max(target * 2, sampleRate / 50));
                reserve = 0;
            }
        }
        public void Write(float[] samples, int frames)
        {
            lock (sync)
            {
                if (count + frames > Math.Max(maximum, frames + reserve))
                {
                    int discard = Math.Min(count, Math.Max(0, count + frames - Math.Max(target + reserve, frames)));
                    read = (read + discard) % ring.Length; count -= discard; Dropouts++;
                    currentVolume = 0; // Fade into the new position instead of a hard splice.
                }
                for (int i = 0; i < frames; i++)
                {
                    ring[write] = samples[i]; write = (write + 1) % ring.Length;
                    if (count == ring.Length) read = (read + 1) % ring.Length; else count++;
                }
            }
        }
        public int Read(float[] buffer, int offset, int requested)
        {
            lock (sync)
            {
                if (!primed)
                {
                    if (count < Math.Max(target, requested) + reserve) { Array.Clear(buffer, offset, requested); return requested; }
                    primed = true;
                }
                int available = Math.Min(requested, count);
                float volume = engine.Monitoring ? Math.Max(0, Math.Min(1, engine.MonitorLevel)) : 0;
                for (int i = 0; i < available; i++)
                {
                    currentVolume += (volume - currentVolume) * smoothing;
                    buffer[offset + i] = ring[read] * currentVolume;
                    read = (read + 1) % ring.Length;
                }
                count -= available;
                if (available < requested)
                {
                    Array.Clear(buffer, offset + available, requested - available);
                    Dropouts++; primed = false; currentVolume = 0;
                    // Add only a small safety reserve after a real underrun. Cap it
                    // at one render buffer so repeated glitches never accumulate latency.
                    reserve = Math.Min(target, reserve + Math.Max(sampleRate / 1000, requested / 4));
                }
                return requested;
            }
        }
    }

    internal static class AudioConvert
    {
        static readonly Guid FloatSubtype = new Guid("00000003-0000-0010-8000-00aa00389b71");
        public static bool IsFloat(WaveFormat f)
        {
            var ext = f as WaveFormatExtensible;
            return f.Encoding == WaveFormatEncoding.IeeeFloat || (ext != null && ext.SubFormat == FloatSubtype);
        }
        public static void DecodeChannel(byte[] bytes, int frames, WaveFormat f, int channel, float[] target)
        {
            int size = f.BitsPerSample / 8;
            bool floating = IsFloat(f);
            for (int i = 0, p = channel * size; i < frames; i++, p += f.BlockAlign)
            {
                float value;
                if (floating && size == 4) value = BitConverter.ToSingle(bytes, p);
                else if (!floating && size == 2) value = (short)(bytes[p] | bytes[p + 1] << 8) / 32768f;
                else if (!floating && size == 3) value = ((bytes[p] << 8 | bytes[p + 1] << 16 | bytes[p + 2] << 24) >> 8) / 8388608f;
                else if (!floating && size == 4) value = BitConverter.ToInt32(bytes, p) / 2147483648f;
                else throw new NotSupportedException("Formato de áudio não suportado: " + f);
                target[i] = float.IsNaN(value) || float.IsInfinity(value) ? 0 : value;
            }
        }
    }

    internal sealed class OutputAdapter : IWaveProvider
    {
        readonly ISampleProvider source;
        float[] mono = new float[16384];
        readonly bool floating;
        public WaveFormat WaveFormat { get; private set; }
        public OutputAdapter(ISampleProvider source, WaveFormat format)
        {
            this.source = source; WaveFormat = format; floating = AudioConvert.IsFloat(format);
            if ((floating && format.BitsPerSample != 32) || (!floating && format.BitsPerSample != 16 && format.BitsPerSample != 24 && format.BitsPerSample != 32))
                throw new NotSupportedException("Formato de saída não suportado: " + format);
        }
        public int Read(byte[] buffer, int offset, int count)
        {
            int frames = count / WaveFormat.BlockAlign;
            if (frames > mono.Length) mono = new float[frames];
            int received = source.Read(mono, 0, frames);
            if (received < frames) Array.Clear(mono, Math.Max(0, received), frames - Math.Max(0, received));
            int size = WaveFormat.BitsPerSample / 8, pos = offset;
            for (int i = 0; i < frames; i++)
            {
                float sample = mono[i];
                float x = float.IsNaN(sample) || float.IsInfinity(sample) ? 0 : Math.Max(-1, Math.Min(0.999999f, sample));
                mono[i] = x;
                // BlockCopy avoids allocating a byte[] per sample for float output.
                for (int c = 0; c < WaveFormat.Channels; c++, pos += size)
                {
                    if (floating) Buffer.BlockCopy(mono, i * 4, buffer, pos, 4);
                    else
                    {
                        int value = size == 2 ? (int)(x * 32767) : size == 3 ? (int)(x * 8388607) : (int)(x * 2147483647.0);
                        buffer[pos] = (byte)value; buffer[pos + 1] = (byte)(value >> 8);
                        if (size >= 3) buffer[pos + 2] = (byte)(value >> 16);
                        if (size == 4) buffer[pos + 3] = (byte)(value >> 24);
                    }
                }
            }
            return frames * WaveFormat.BlockAlign;
        }
    }

    internal sealed class SessionRecorder : IDisposable
    {
        sealed class Block { public float[] Dry, Wet; public int Count; }
        readonly ConcurrentQueue<Block> pending = new ConcurrentQueue<Block>();
        readonly AutoResetEvent ready = new AutoResetEvent(false);
        readonly Thread writer;
        readonly Pcm24Writer dryFile, wetFile;
        volatile bool finishing;
        int queuedFrames;
        long frames;
        readonly int maxFrames;
        public long Frames { get { return Interlocked.Read(ref frames); } }
        public string WetPath { get; private set; }
        public Exception Failure { get; private set; }
        public SessionRecorder(string stem, int rate)
        {
            WetPath = stem + "_FX.wav";
            maxFrames = rate * 5;
            dryFile = new Pcm24Writer(stem + "_DRY.wav", rate);
            try { wetFile = new Pcm24Writer(WetPath, rate); }
            catch { dryFile.Dispose(); throw; }
            writer = new Thread(WriteLoop) { IsBackground = true, Name = "SONORA WAV writer" };
            writer.Start();
        }
        public bool Enqueue(float[] dry, float[] wet, int count)
        {
            if (finishing || Failure != null || queuedFrames + count > maxFrames) return false;
            var block = new Block { Dry = new float[count], Wet = new float[count], Count = count };
            Array.Copy(dry, block.Dry, count); Array.Copy(wet, block.Wet, count);
            Interlocked.Add(ref queuedFrames, count); pending.Enqueue(block); ready.Set(); return true;
        }
        void WriteLoop()
        {
            try
            {
                while (!finishing || !pending.IsEmpty)
                {
                    Block block;
                    if (!pending.TryDequeue(out block)) { ready.WaitOne(100); continue; }
                    dryFile.Write(block.Dry, block.Count); wetFile.Write(block.Wet, block.Count);
                    Interlocked.Add(ref frames, block.Count); Interlocked.Add(ref queuedFrames, -block.Count);
                }
            }
            catch (Exception e) { Failure = e; }
            finally
            {
                try { dryFile.Dispose(); } catch (Exception e) { Failure = e; }
                try { wetFile.Dispose(); } catch (Exception e) { Failure = e; }
            }
        }
        public void Dispose() { finishing = true; ready.Set(); writer.Join(); ready.Dispose(); }
    }

    internal sealed class Pcm24Writer : IDisposable
    {
        readonly BinaryWriter file;
        long samples;
        byte[] bytes = new byte[49152];
        public Pcm24Writer(string path, int rate)
        {
            file = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
            file.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); file.Write(0);
            file.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); file.Write(16);
            file.Write((short)1); file.Write((short)1); file.Write(rate); file.Write(rate * 3);
            file.Write((short)3); file.Write((short)24);
            file.Write(System.Text.Encoding.ASCII.GetBytes("data")); file.Write(0);
        }
        public void Write(float[] signal, int count)
        {
            if ((samples + count) * 3 > uint.MaxValue - 36) throw new IOException("Limite WAV de 4 GB atingido. Inicie uma nova tomada.");
            if (bytes.Length < count * 3) bytes = new byte[count * 3];
            for (int i = 0, p = 0; i < count; i++, p += 3)
            {
                int value = (int)(Math.Max(-1, Math.Min(0.99999988f, signal[i])) * 8388607);
                bytes[p] = (byte)value; bytes[p + 1] = (byte)(value >> 8); bytes[p + 2] = (byte)(value >> 16);
            }
            file.Write(bytes, 0, count * 3); samples += count;
        }
        public void Dispose()
        {
            int pad = (int)(samples * 3 % 2);
            if (pad != 0) file.Write((byte)0);
            file.Seek(4, SeekOrigin.Begin); file.Write((uint)(36 + samples * 3 + pad));
            file.Seek(40, SeekOrigin.Begin); file.Write((uint)(samples * 3)); file.Dispose();
        }
    }
}
