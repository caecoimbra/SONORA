using System;
using System.Threading;
using System.Threading.Tasks;

namespace Sonora
{
    public sealed partial class StudioForm
    {
        private bool audioStarting, closeAfterCalibration, automaticSession;
        private CancellationTokenSource calibrationCancellation;
        private DateTime stabilityCheckpoint;
        private int checkpointDropouts;
        private string activeInput, activeOutput;
        private int activeChannel;

        private async Task<bool> StartAudioAsync()
        {
            if (audioStarting) return false;
            if (inputs.SelectedItem == null || outputs.SelectedItem == null)
                throw new InvalidOperationException("Selecione um microfone e uma saída de áudio disponíveis.");

            activeInput = ((AudioDevice)inputs.SelectedItem).Id;
            activeOutput = ((AudioDevice)outputs.SelectedItem).Id;
            activeChannel = channel.SelectedIndex;
            int requested = bufferOptions[latency.SelectedIndex];
            int mode = driver.SelectedIndex;
            automaticSession = requested == 0;
            PublishSettings();
            var snapshot = settings.Clone();
            bool exclusive = mode != 1;
            string summary = null;
            audioStarting = true;
            calibrationCancellation = new CancellationTokenSource();
            var token = calibrationCancellation.Token;
            RefreshRunningState();
            try
            {
                if (automaticSession)
                {
                    var progress = new Progress<string>(message =>
                    {
                        if (!IsDisposed && audioStarting) info.Text = message;
                    });
                    var result = await Task.Run(() => BufferCalibration.Find(activeInput, activeOutput,
                        activeChannel, snapshot, mode, token, message => ((IProgress<string>)progress).Report(message)), token);
                    requested = result.RequestedMs;
                    exclusive = result.Exclusive;
                    summary = result.Summary;
                }
                token.ThrowIfCancellationRequested();
                engine.Monitoring = monitor.Checked;
                PublishSettings();
                engine.Start(activeInput, activeOutput, requested, exclusive, activeChannel);
                stabilityCheckpoint = DateTime.UtcNow;
                checkpointDropouts = engine.Dropouts;
                info.Text = engine.StartupNotice ?? summary ?? "Áudio ativo com o buffer escolhido.";
                return true;
            }
            catch (OperationCanceledException)
            {
                info.Text = "Teste cancelado. Clique em Cantar com afinação para tentar novamente.";
                return false;
            }
            finally
            {
                audioStarting = false;
                calibrationCancellation.Dispose();
                calibrationCancellation = null;
                if (!IsDisposed) RefreshRunningState();
                if (closeAfterCalibration) Close();
            }
        }

        private void CheckAutomaticStability()
        {
            if (!automaticSession || !engine.IsRunning || audioStarting) return;
            if ((DateTime.UtcNow - stabilityCheckpoint).TotalSeconds < 5) return;
            int newDropouts = engine.Dropouts - checkpointDropouts;
            checkpointDropouts = engine.Dropouts;
            stabilityCheckpoint = DateTime.UtcNow;
            if (newDropouts < 3) return;
            if (engine.IsRecording)
            {
                info.Text = "Há interrupções no retorno. A tomada continua gravando; encerre o áudio depois para testar um buffer maior.";
                return;
            }
            int previous = engine.RequestedLatencyMs;
            if (previous >= 100)
            {
                info.Text = "O retorno continua instável com buffer de 100 ms. Confira a conexão e o driver do dispositivo.";
                return;
            }
            int next = Math.Min(100, Math.Max(previous + 2, previous * 2));
            bool exclusive = engine.OutputExclusive;
            bool wasMonitoring = engine.Monitoring;
            try
            {
                engine.Stop();
                engine.Monitoring = wasMonitoring;
                engine.Start(activeInput, activeOutput, next, exclusive, activeChannel);
                checkpointDropouts = engine.Dropouts;
                info.Text = "O retorno apresentou interrupções. Buffer aumentado para " + next + " ms para estabilizar a escuta.";
            }
            catch (Exception ex)
            {
                automaticSession = false;
                ShowError("Não foi possível reajustar o áudio. " + ex.Message);
                RefreshRunningState();
            }
        }
    }
}
