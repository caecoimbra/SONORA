using System;
using System.Collections.Generic;
using System.Threading;
using Sonora;

internal static class CalibrationTests
{
    private static int passed, failed;
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
    private static void Test(string name, Action action)
    {
        try { action(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
    }
    private static CalibrationObservation Audio(int requested, bool exclusive, double playback, int dropouts)
    {
        return new CalibrationObservation
        {
            RequestedMs = requested, Exclusive = exclusive, PlaybackMs = playback, CaptureMs = 10,
            Running = true, Packets = 160, Frames = 76800, SampleRate = 48000,
            DurationMs = 1600, Queue95Ms = 5, Dropouts = dropouts
        };
    }
    public static int Main()
    {
        Test("Buffers respect rounded driver minimum and include the driver default", delegate
        {
            int[] candidates = BufferCalibration.BuildCandidates(7.2, 11.8);
            Check(candidates[0] == 8, "truncated minimum period");
            Check(Array.IndexOf(candidates, 12) >= 0, "missing default period");
            for (int i = 1; i < candidates.Length; i++) Check(candidates[i] > candidates[i - 1], "duplicate or unsorted buffer");
            Check(BufferCalibration.BuildCandidates(1, 10)[0] == 1, "small supported period excluded");
            Check(BufferCalibration.BuildCandidates(Double.NaN, Double.PositiveInfinity)[0] >= 1, "invalid period accepted");
        });
        Test("Automatic mode compares observed contributions rather than requested buffer", delegate
        {
            var result = BufferCalibration.FindCore(3, 10, 0, CancellationToken.None, null,
                delegate(int ms, bool exclusive) { return Audio(ms, exclusive, exclusive ? 5 : 22, 0); });
            Check(result.VerifiedStable && result.Exclusive, "did not choose shorter negotiated contribution");
            Check(result.EstimatedBufferMs == 20, "wrong software estimate");
        });
        Test("Shared mode wins ties and explicit shared mode stays shared", delegate
        {
            var result = BufferCalibration.FindCore(3, 10, 0, CancellationToken.None, null,
                delegate(int ms, bool exclusive) { return Audio(ms, exclusive, 10, 0); });
            Check(!result.Exclusive, "exclusive mode won equal latency");
            int calls = 0;
            result = BufferCalibration.FindCore(3, 10, 1, CancellationToken.None, null,
                delegate(int ms, bool exclusive) { Check(!exclusive, "explicit shared mode overridden"); calls++; return Audio(ms, exclusive, 10, 0); });
            Check(calls == 1 && !result.Exclusive, "unnecessary retries after stable result");
        });
        Test("Interrupted smaller buffers are rejected before a stable larger one", delegate
        {
            var attempts = new List<int>();
            var result = BufferCalibration.FindCore(3, 10, 2, CancellationToken.None, null,
                delegate(int ms, bool exclusive)
                {
                    attempts.Add(ms);
                    return Audio(ms, exclusive, ms, ms < 5 ? 1 : 0);
                });
            Check(result.VerifiedStable && result.RequestedMs == 5, "unstable small buffer selected");
            Check(attempts[0] == 3 && attempts.Count == 3, "candidates not tested in ascending order");
        });
        Test("Stalls, stream errors and processing above budget fail stability", delegate
        {
            var observation = Audio(5, true, 5, 0);
            observation.Frames = 1000;
            Check(!observation.Stable, "stalled stream marked stable");
            observation.Frames = 76800; observation.Packets = 2;
            Check(!observation.Stable, "insufficient packets marked stable");
            observation.Packets = 160; observation.OverBudgetSamples = 1;
            Check(!observation.Stable, "DSP overload marked stable");
            observation.OverBudgetSamples = 0; observation.Error = "capture failed";
            Check(!observation.Stable && !observation.HasAudio, "failed capture marked usable");
        });
        Test("Unverified fallback has a warning and total failure throws", delegate
        {
            var result = BufferCalibration.FindCore(3, 10, 1, CancellationToken.None, null,
                delegate(int ms, bool exclusive) { return Audio(ms, exclusive, ms, 1); });
            Check(!result.VerifiedStable && result.Summary.Contains("interrupções"), "fallback falsely advertised stable");
            bool threw = false;
            try
            {
                BufferCalibration.FindCore(3, 10, 1, CancellationToken.None, null,
                    delegate(int ms, bool exclusive) { return new CalibrationObservation { Error = "missing device" }; });
            }
            catch (InvalidOperationException) { threw = true; }
            Check(threw, "missing devices returned fake usable profile");
        });
        Test("Cancellation propagates before fallback selection", delegate
        {
            using (var cancel = new CancellationTokenSource())
            {
                bool threw = false;
                try
                {
                    BufferCalibration.FindCore(3, 10, 1, cancel.Token, null,
                        delegate(int ms, bool exclusive) { cancel.Cancel(); return Audio(ms, exclusive, ms, 0); });
                }
                catch (OperationCanceledException) { threw = true; }
                Check(threw, "cancellation became fallback result");
            }
        });
        Test("Slow shared attempts preserve a separate test budget for exclusive mode", delegate
        {
            double elapsed = 0;
            bool exclusiveTested = false;
            var result = BufferCalibration.FindCore(3, 10, 0, CancellationToken.None, null,
                delegate(int ms, bool exclusive)
                {
                    elapsed += 9000;
                    if (exclusive) exclusiveTested = true;
                    return Audio(ms, exclusive, exclusive ? 3 : 22, exclusive ? 0 : 5);
                }, () => elapsed);
            Check(exclusiveTested && result.Exclusive && result.VerifiedStable,
                "shared mode consumed the exclusive test budget");
        });
        Console.WriteLine("Calibration tests: " + passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }
}
