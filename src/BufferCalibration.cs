using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using NAudio.CoreAudioApi;

namespace Sonora
{
    public sealed class CalibrationResult
    {
        public int RequestedMs;
        public bool Exclusive;
        // Sum of observed software buffer contributions, never measured physical round-trip latency.
        public double EstimatedBufferMs;
        public bool VerifiedStable;
        public string Summary;
    }

    internal sealed class CalibrationObservation
    {
        internal int RequestedMs;
        internal bool Exclusive;
        internal bool Running;
        internal long Packets;
        internal long Frames;
        internal int SampleRate;
        internal int Dropouts;
        internal int OverBudgetSamples;
        internal double DurationMs;
        internal double CaptureMs;
        internal double PlaybackMs;
        internal double Queue95Ms;
        internal string Error;

        internal bool HasAudio
        {
            get
            {
                return Running && Error == null && SampleRate > 0 && Packets >= 24 && DurationMs >= 1500 &&
                    Frames >= SampleRate * DurationMs / 1000 * 0.85;
            }
        }
        internal bool Stable
        {
            get
            {
                return HasAudio && Dropouts == 0 && OverBudgetSamples == 0;
            }
        }
        internal double Estimate
        {
            get { return Math.Max(0, CaptureMs) + Math.Max(0, PlaybackMs) + Math.Max(0, Queue95Ms); }
        }
    }

    public static class BufferCalibration
    {
        /// <summary>
        /// Run on a worker while the normal engine is stopped. Opens the selected endpoints
        /// with muted monitoring and no recorder. Each candidate receives a short, finite test.
        /// </summary>
        public static CalibrationResult Find(string inputId, string outputId, int channel,
            DspSettings settings, int mode, CancellationToken token, Action<string> progress)
        {
            if (mode < 0 || mode > 2) throw new ArgumentOutOfRangeException("mode");
            token.ThrowIfCancellationRequested();
            double minimum = 3, sharedPeriod = 10;
            using (var devices = new MMDeviceEnumerator())
            using (var input = devices.GetDevice(inputId))
            using (var output = devices.GetDevice(outputId))
            {
                // Device identity is used only for endpoint opening. Driver periods, rather
                // than vendor/model names, determine which buffer sizes are worth trying.
                using (var client = input.AudioClient)
                {
                    if (client.MixFormat.Channels <= channel || channel < 0)
                        throw new InvalidOperationException("O canal de entrada escolhido não existe neste microfone.");
                    if (client.MixFormat.SampleRate < 16000 || client.MixFormat.SampleRate > 192000)
                        throw new NotSupportedException("Selecione no Windows um formato de microfone entre 16 e 192 kHz.");
                    sharedPeriod = Math.Max(1, client.DefaultDevicePeriod / 10000.0);
                }
                using (var client = output.AudioClient)
                {
                    minimum = Math.Max(1, client.MinimumDevicePeriod / 10000.0);
                    sharedPeriod = Math.Max(sharedPeriod, client.DefaultDevicePeriod / 10000.0);
                }
            }
            DspSettings snapshot = (settings ?? new DspSettings()).Clone();
            return FindCore(minimum, sharedPeriod, mode, token, progress,
                delegate(int milliseconds, bool exclusive)
                {
                    return Observe(inputId, outputId, channel, snapshot, milliseconds, exclusive, token);
                });
        }

        internal static int[] BuildCandidates(double minimumMs, double defaultMs)
        {
            // WASAPI periods use 100 ns units; the backend requests whole milliseconds.
            int minimum = SafePeriod(minimumMs, 1);
            int normal = SafePeriod(defaultMs, 10);
            var candidates = new SortedSet<int>();
            candidates.Add(minimum);
            candidates.Add(Math.Min(100, minimum + Math.Max(1, minimum / 2)));
            candidates.Add(Math.Max(minimum, normal));
            foreach (int value in new[] { 3, 5, 10, 20, 40, 80, 100 })
                if (value >= minimum) candidates.Add(value);
            var result = new int[candidates.Count];
            candidates.CopyTo(result);
            return result;
        }

        private static int SafePeriod(double value, int fallback)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value) || value <= 0) value = fallback;
            return Math.Max(1, Math.Min(100, (int)Math.Ceiling(Math.Min(100, value))));
        }

        internal static CalibrationResult FindCore(double minimumMs, double defaultMs, int mode,
            CancellationToken token, Action<string> progress, Func<int, bool, CalibrationObservation> probe,
            Func<double> elapsedMilliseconds = null)
        {
            CalibrationObservation best = null, usable = null;
            string lastError = null;
            var total = Stopwatch.StartNew();
            if (elapsedMilliseconds == null) elapsedMilliseconds = () => total.Elapsed.TotalMilliseconds;
            bool[] modes = mode == 1 ? new[] { false } : mode == 2 ? new[] { true, false } : new[] { false, true };
            foreach (bool exclusive in modes)
            {
                if (mode == 2 && best != null) break;
                double modeStarted = elapsedMilliseconds();
                double modeBudget = modes.Length == 1 ? 16000 : 8000;
                int[] candidates = BuildCandidates(exclusive ? minimumMs : 1, defaultMs);
                foreach (int requested in candidates)
                {
                    token.ThrowIfCancellationRequested();
                    // Reserve a separate budget for each mode so a slow shared-mode
                    // test cannot prevent trying a stable exclusive-mode stream.
                    if (elapsedMilliseconds() - modeStarted > modeBudget) break;
                    if (progress != null) progress("Testando " + (exclusive ? "exclusivo" : "compartilhado") +
                        " · " + requested + " ms · retorno silenciado");
                    CalibrationObservation observed = probe(requested, exclusive);
                    token.ThrowIfCancellationRequested();
                    if (observed == null) continue;
                    if (observed.Error != null) lastError = observed.Error;
                    if (observed.HasAudio && (usable == null || observed.Dropouts < usable.Dropouts ||
                        (observed.Dropouts == usable.Dropouts && observed.Estimate < usable.Estimate))) usable = observed;
                    if (observed.Stable)
                    {
                        // Prefer shared audio in a tie; it allows music from other apps.
                        if (best == null || observed.Estimate < best.Estimate - 0.5) best = observed;
                        break;
                    }
                    // Exclusive may have fallen back inside AudioEngine.Start. Shared will
                    // be tested independently, so do not repeat an unsupported exclusive mode.
                    if (exclusive && !observed.Exclusive) break;
                }
            }
            var chosen = best ?? usable;
            if (chosen == null)
                throw new InvalidOperationException("Não foi possível receber áudio estável dos dispositivos selecionados. " +
                    (lastError ?? "Confira a conexão e o canal do microfone."));
            bool verified = best != null;
            return new CalibrationResult
            {
                RequestedMs = chosen.RequestedMs,
                Exclusive = chosen.Exclusive,
                EstimatedBufferMs = chosen.Estimate,
                VerifiedStable = verified,
                Summary = verified
                    ? "Calibrado · " + (chosen.Exclusive ? "exclusivo" : "compartilhado") + " · " +
                        chosen.RequestedMs + " ms solicitados · sem interrupções no teste"
                    : "Foi possível abrir o áudio, mas o teste teve interrupções. Use um buffer maior ou confira o driver."
            };
        }

        private static CalibrationObservation Observe(string inputId, string outputId, int channel,
            DspSettings settings, int requested, bool exclusive, CancellationToken token)
        {
            var result = new CalibrationObservation { RequestedMs = requested, Exclusive = exclusive };
            using (var engine = new AudioEngine())
            {
                string error = null;
                engine.Error += delegate(string message) { Interlocked.Exchange(ref error, message); };
                engine.Settings = settings.Clone();
                engine.Monitoring = false;
                try
                {
                    token.ThrowIfCancellationRequested();
                    engine.Start(inputId, outputId, requested, exclusive, channel);
                    Pause(400, token);
                    long packets = engine.CapturePackets;
                    long frames = engine.CapturedFrames;
                    int dropouts = engine.Dropouts;
                    // Longer driver packets need enough observations to distinguish real
                    // capture from a stream which only produced its initial packet.
                    double packetMs = Math.Max(1, engine.CaptureBufferMs);
                    double duration = Math.Min(4000, Math.Max(1600, packetMs * 28));
                    var queue = new List<double>();
                    var clock = Stopwatch.StartNew();
                    while (clock.Elapsed.TotalMilliseconds < duration && engine.IsRunning)
                    {
                        Pause(50, token);
                        queue.Add(1000.0 * engine.QueueSamples / engine.SampleRate);
                        if (engine.CaptureBufferMs > 0 && engine.ProcessingMs >= engine.CaptureBufferMs)
                            result.OverBudgetSamples++;
                        if (Interlocked.CompareExchange(ref error, null, null) != null) break;
                    }
                    result.DurationMs = clock.Elapsed.TotalMilliseconds;
                    result.Running = engine.IsRunning;
                    result.Packets = engine.CapturePackets - packets;
                    result.Frames = engine.CapturedFrames - frames;
                    result.SampleRate = engine.SampleRate;
                    result.Dropouts = engine.Dropouts - dropouts;
                    result.Exclusive = engine.OutputExclusive;
                    result.CaptureMs = engine.CaptureBufferMs;
                    result.PlaybackMs = engine.NegotiatedPlaybackBufferMs > 0
                        ? engine.NegotiatedPlaybackBufferMs : engine.RequestedLatencyMs;
                    queue.Sort();
                    if (queue.Count > 0) result.Queue95Ms = queue[Math.Min(queue.Count - 1, (int)(queue.Count * 0.95))];
                    result.Error = Interlocked.CompareExchange(ref error, null, null);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception failure)
                {
                    result.Running = false;
                    result.Error = failure.Message;
                }
            }
            return result;
        }

        private static void Pause(int milliseconds, CancellationToken token)
        {
            if (token.WaitHandle.WaitOne(milliseconds)) token.ThrowIfCancellationRequested();
        }
    }
}
