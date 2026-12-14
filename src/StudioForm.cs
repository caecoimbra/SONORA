using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace Sonora
{
    public sealed partial class StudioForm : Form
    {
        private static Color Bg { get { return StudioTheme.Background; } }
        private static Color Card { get { return StudioTheme.Surface; } }
        private static Color Inset { get { return StudioTheme.Field; } }
        private static Color Ink { get { return StudioTheme.Text; } }
        private static Color Muted { get { return StudioTheme.Muted; } }
        private static Color Mint { get { return StudioTheme.Accent; } }
        private readonly AudioEngine engine = new AudioEngine();
        private DspSettings settings = new DspSettings();
        private readonly Dictionary<string, StudioSlider> sliders = new Dictionary<string, StudioSlider>();
        private ComboBox inputs, outputs, driver, latency, channel, preset, key, scale;
        private Button connect, record, folderButton;
        private CheckBox monitor, tune, gate, highPass, compressor;
        private Label status, session, pitch, pitchDetail, health, info, recordTime;
        private StudioLevelMeter inputMeter, outputMeter;
        private StudioPitchMeter pitchMeter; private IntonationHistory history;
        private readonly Timer timer = new Timer();
        private bool updating;
        private string recordingFolder;

        public StudioForm()
        {
            StudioTheme.Load(); Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); Text = "SONORA • Estúdio de voz";
            Name = "SonoraStudio";
            AccessibleName = "SONORA estúdio de voz";
            ClientSize = new Size(1180, 820);
            MinimumSize = new Size(1000, 720);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);
            BackColor = Bg;
            ForeColor = Ink;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            recordingFolder = LoadRecordingFolder();
            BuildLayout();
            engine.Error += OnAudioError;
            LoadDevices();
            ApplyPreset("Ao vivo");
            RefreshRunningState();
            timer.Interval = 60;
            timer.Tick += UpdateStatus;
            timer.Start();
            FormClosing += OnClosing;
        }

        private Panel BuildDevices()
        {
            Panel p = CardPanel("Dispositivos", "WASAPI • áudio local", 326);
            inputs = Combo("Microfone de entrada"); outputs = Combo("Dispositivo de saída");
            PlaceField(p, "ENTRADA · MICROFONE", inputs, 56);
            PlaceField(p, "SAÍDA · FONES", outputs, 115);
            TableLayoutPanel options = TwoColumns(); options.Location = new Point(16, 174); options.Height = 59; options.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; options.Width = p.Width - 32;
            driver = Combo("Modo da saída WASAPI"); driver.Items.AddRange(new object[] { "Automático · menor atraso", "Compartilhado · outros apps", "Exclusivo · só SONORA" }); driver.SelectedIndex = 0;
            latency = Combo("Buffer solicitado em milissegundos"); latency.Items.AddRange(new object[] { "Automático · testar estabilidade", "3 ms", "5 ms", "10 ms", "20 ms", "40 ms", "80 ms" }); latency.SelectedIndex = 0;
            options.Controls.Add(Field("DRIVER", driver), 0, 0); options.Controls.Add(Field("BUFFER SOLICITADO", latency), 1, 0); p.Controls.Add(options);
            TableLayoutPanel bottom = TwoColumns(); bottom.Location = new Point(16, 239); bottom.Height = 62; bottom.Width = p.Width - 32; bottom.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            channel = Combo("Canal físico do microfone"); channel.Items.AddRange(new object[] { "Canal 1 / mono", "Canal 2" }); channel.SelectedIndex = 0;
            Button refresh = ActionButton("Atualizar dispositivos", Inset, Ink, 150); refresh.Dock = DockStyle.Bottom; refresh.Height = 31; refresh.Margin = new Padding(5, 20, 0, 0); refresh.Click += delegate { LoadDevices(); };
            bottom.Controls.Add(Field("CANAL DE ENTRADA", channel), 0, 0); bottom.Controls.Add(refresh, 1, 0); p.Controls.Add(bottom);
            return p;
        }

        private Panel BuildMonitor()
        {
            Panel p = CardPanel("Retorno nos fones", "Retorno processado", 316);
            monitor = Check("Ouvir minha voz com efeitos", false);
            monitor.Location = new Point(16, 65); monitor.Width = 300;
            monitor.CheckedChanged += delegate { engine.Monitoring = monitor.Checked; };
            p.Controls.Add(monitor);
            inputMeter = new StudioLevelMeter("ENTRADA"); outputMeter = new StudioLevelMeter("SAÍDA");
            inputMeter.Location = new Point(16, 104); inputMeter.Width = p.Width - 32; inputMeter.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            outputMeter.Location = new Point(16, 158); outputMeter.Width = p.Width - 32; outputMeter.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            p.Controls.Add(inputMeter); p.Controls.Add(outputMeter);
            var level = AddSlider("monitor", "Volume dos fones", 0, 100, 35, "%");
            level.Dock = DockStyle.None; level.SetBounds(16,211,p.Width-32,58);
            level.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(level);
            Label hint = TextLabel("Se ouvir a voz seca junto, desative o retorno direto do fone ou da interface e a opção Escutar o dispositivo no Windows.", 8, FontStyle.Regular, Muted);
            hint.Location = new Point(16, 272); hint.Size = new Size(p.Width - 32, 34); hint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(hint);
            return p;
        }

        private Panel BuildRecording()
        {
            Panel p = CardPanel("Gravação", "WAV de 24 bits · original e voz com efeitos", 260);
            recordTime = TextLabel("00:00", 25, FontStyle.Bold, Ink);
            recordTime.SetBounds(15, 52, 130, 44);
            session = TextLabel("Pronto para gravar", 9, FontStyle.Regular, Muted);
            session.SetBounds(16, 100, p.Width - 32, 23);
            session.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Label destinationTitle = TextLabel("SALVAR EM", 8, FontStyle.Bold, Muted);
            destinationTitle.SetBounds(16, 125, 140, 19);
            recordingDestination = TextLabel(recordingFolder, 9, FontStyle.Regular, Ink);
            recordingDestination.SetBounds(16, 146, p.Width - 32, 30);
            recordingDestination.AutoEllipsis = true;
            recordingDestination.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            folderButton = ActionButton("Abrir pasta", Inset, Ink, 130);
            chooseRecordingFolder = ActionButton("Escolher pasta…", Inset, Ink, 152);
            var folderActions = new FlowLayoutPanel
            {
                Location = new Point(8, 182), Size = new Size(p.Width - 16, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, WrapContents = false
            };
            folderButton.Height = chooseRecordingFolder.Height = 32;
            folderButton.Click += OpenRecordingFolder;
            chooseRecordingFolder.Click += ChooseRecordingFolder;
            folderActions.Controls.Add(folderButton);
            folderActions.Controls.Add(chooseRecordingFolder);
            lastTakeButton = ActionButton("Localizar última tomada", Inset, Ink, 225);
            lastTakeButton.SetBounds(16, 219, 225, 32);
            lastTakeButton.Enabled = false;
            lastTakeButton.Click += LocateLastTake;
            p.Controls.Add(recordTime);
            p.Controls.Add(session);
            p.Controls.Add(destinationTitle);
            p.Controls.Add(recordingDestination);
            p.Controls.Add(folderActions);
            p.Controls.Add(lastTakeButton);
            p.Disposed += delegate { recordingPathTip.Dispose(); };
            RefreshRecordingLocation();
            return p;
        }

        private Panel BuildTune()
        {
            Panel p = CardPanel("Afinação ao vivo", "Nota-alvo e desvio da entrada", 391);
            tune = Check("Correção de afinação", false); tune.Location = new Point(16, 61); tune.Width = 210; tune.CheckedChanged += SettingsChanged; p.Controls.Add(tune);
            pitch = TextLabel("—", 27, FontStyle.Bold, Mint); pitch.Location = new Point(410, 43); pitch.Size = new Size(105, 45); pitch.Anchor = AnchorStyles.Top | AnchorStyles.Right; p.Controls.Add(pitch);
            pitchDetail = TextLabel("Aguardando voz", 8, FontStyle.Regular, Muted); pitchDetail.Location = new Point(468, 88); pitchDetail.Width = 145; pitchDetail.Anchor = AnchorStyles.Top | AnchorStyles.Right; pitchDetail.TextAlign = ContentAlignment.MiddleRight; p.Controls.Add(pitchDetail);
            key = Combo("Tônica da música"); key.Items.AddRange(new object[] { "Dó (C)", "Dó♯ (C#)", "Ré (D)", "Ré♯ (D#)", "Mi (E)", "Fá (F)", "Fá♯ (F#)", "Sol (G)", "Sol♯ (G#)", "Lá (A)", "Lá♯ (A#)", "Si (B)" }); key.SelectedIndex = 0;
            scale = Combo("Escala de correção"); scale.Items.AddRange(new object[] { "Cromática", "Maior", "Menor natural" }); scale.SelectedIndex = 0;
            key.SelectedIndexChanged += SettingsChanged; scale.SelectedIndexChanged += SettingsChanged;
            TableLayoutPanel choices = TwoColumns(); choices.Location = new Point(16, 94); choices.Width = 350; choices.Height = 59; choices.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            choices.Controls.Add(Field("TOM", key), 0, 0); choices.Controls.Add(Field("ESCALA", scale), 1, 0); p.Controls.Add(choices);
            TableLayoutPanel rows = TwoColumns(); rows.Location = new Point(12, 159); rows.Size = new Size(p.Width - 24, 67); rows.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            rows.Controls.Add(AddSlider("tune", "Intensidade", 0, 100, 75, "%"), 0, 0); rows.Controls.Add(AddSlider("retune", "Resposta", 0, 200, 45, " ms"), 1, 0); p.Controls.Add(rows);
            pitchMeter = new StudioPitchMeter(); pitchMeter.Location = new Point(18, 234); pitchMeter.Size = new Size(p.Width - 36, 42); pitchMeter.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(pitchMeter);
            var traceTitle = TextLabel("Entonação da entrada   ·   últimos 5 s", 9, FontStyle.Regular, Muted);
            traceTitle.SetBounds(18,279,310,20); p.Controls.Add(traceTitle);
            history = new IntonationHistory(); history.SetBounds(18,302,p.Width-36,70);
            history.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(history);
            return p;
        }

        private Panel BuildDynamics()
        {
            Panel p = CardPanel("Dinâmica", "Voz estável, sem sobrecarga", 235);
            gate = Check("Noise gate", true); gate.Location = new Point(16, 52); gate.Width = 160; gate.CheckedChanged += SettingsChanged;
            compressor = Check("Compressor", true); compressor.Location = new Point(331, 52); compressor.Width = 185; compressor.Anchor = AnchorStyles.Top | AnchorStyles.Right; compressor.CheckedChanged += SettingsChanged;
            p.Controls.Add(gate); p.Controls.Add(compressor);
            TableLayoutPanel grid = TwoColumns(); grid.Location = new Point(12, 84); grid.Size = new Size(p.Width - 24, 136); grid.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top; grid.RowCount = 2;
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            grid.Controls.Add(AddSlider("input", "Ganho de entrada", -18, 24, 0, " dB"), 0, 0);
            grid.Controls.Add(AddSlider("comp", "Limiar compressor", -40, 0, -18, " dB"), 1, 0);
            grid.Controls.Add(AddSlider("gate", "Limiar do gate", -70, -15, -50, " dB"), 0, 1);
            grid.Controls.Add(AddSlider("ratio", "Compressão", 10, 80, 30, ":1", .1), 1, 1);
            p.Controls.Add(grid); return p;
        }

        private Panel BuildTone()
        {
            Panel p = CardPanel("Equalização", "Filtro e equalização", 235);
            highPass = Check("Corte de graves · 80 Hz", true); highPass.Location = new Point(16, 52); highPass.Width = 260; highPass.CheckedChanged += SettingsChanged; p.Controls.Add(highPass);
            TableLayoutPanel grid = TwoColumns(); grid.Location = new Point(12, 84); grid.Size = new Size(p.Width - 24, 136); grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; grid.RowCount = 2;
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            grid.Controls.Add(AddSlider("low", "Corpo · graves", -12, 12, 0, " dB"), 0, 0);
            grid.Controls.Add(AddSlider("presence", "Presença", -12, 12, 2, " dB"), 1, 0);
            grid.Controls.Add(AddSlider("air", "Brilho · ar", -12, 12, 1, " dB"), 0, 1);
            grid.Controls.Add(AddSlider("saturation", "Saturação", 0, 100, 4, "%"), 1, 1);
            p.Controls.Add(grid); return p;
        }

        private Panel BuildSpace()
        {
            Panel p = CardPanel("Espaço e saída", "Delay, reverb e proteção de picos", 294);
            TableLayoutPanel grid = TwoColumns(); grid.Location = new Point(12, 57); grid.Size = new Size(p.Width - 24, 204); grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; grid.RowCount = 3;
            for (int i = 0; i < 3; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333F));
            grid.Controls.Add(AddSlider("delay", "Delay · mistura", 0, 50, 0, "%"), 0, 0);
            grid.Controls.Add(AddSlider("delaytime", "Tempo do delay", 60, 700, 250, " ms"), 1, 0);
            grid.Controls.Add(AddSlider("feedback", "Repetições do delay", 0, 75, 20, "%"), 0, 1);
            grid.Controls.Add(AddSlider("reverb", "Reverb · mistura", 0, 50, 8, "%"), 1, 1);
            grid.Controls.Add(AddSlider("output", "Ganho de saída", -30, 6, -3, " dB"), 0, 2);
            
            p.Controls.Add(grid);
            health = TextLabel("Limitador ativo · arquivos gravados antes do volume dos fones", 8, FontStyle.Regular, Muted); health.Location = new Point(16, 264); health.Size = new Size(p.Width - 32, 22); health.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(health);
            return p;
        }

        private void LoadDevices()
        {
            if (engine.IsRunning || audioStarting) { info.Text = "Encerre o áudio antes de atualizar os dispositivos."; return; }
            try
            {
                string oldInput = inputs.SelectedItem == null ? null : ((AudioDevice)inputs.SelectedItem).Id;
                string oldOutput = outputs.SelectedItem == null ? null : ((AudioDevice)outputs.SelectedItem).Id;
                inputs.Items.Clear(); outputs.Items.Clear();
                foreach (AudioDevice d in AudioEngine.GetInputs()) inputs.Items.Add(d);
                foreach (AudioDevice d in AudioEngine.GetOutputs()) outputs.Items.Add(d);
                SelectDevice(inputs, oldInput); SelectDevice(outputs, oldOutput);
                if (inputs.Items.Count == 0 || outputs.Items.Count == 0) info.Text = "Conecte um microfone e uma saída de áudio. Depois, atualize os dispositivos.";
            }
            catch (Exception ex) { ShowError("Não foi possível listar os dispositivos: " + ex.Message); }
        }

        private static void SelectDevice(ComboBox combo, string id)
        {
            for (int i = 0; i < combo.Items.Count; i++) if (((AudioDevice)combo.Items[i]).Id == id) { combo.SelectedIndex = i; return; }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private async void ToggleAudio(object sender, EventArgs e)
        {
            try
            {
                if (audioStarting) { calibrationCancellation.Cancel(); return; }
                if (engine.IsRunning) { engine.Stop(); session.Text = "Sessão encerrada · WAV salvo ao parar"; }
                else { tune.Checked = true; monitor.Checked = true; await StartAudioAsync(); }
            }
            catch (Exception ex) { if (!IsDisposed) ShowError(ex.Message); }
            if (!IsDisposed) RefreshRunningState();
        }

        private async void ToggleRecording(object sender, EventArgs e)
        {
            try
            {
                if (audioStarting) return;
                if (engine.IsRecording) { engine.StopRecording(); session.Text = "Original e processado salvos"; info.Text = "Tomada salva em " + engine.RecordingFolder; }
                else { if (!engine.IsRunning && !await StartAudioAsync()) return; engine.StartRecording(recordingFolder); session.Text = "● Gravando original + processado"; }
            }
            catch (Exception ex) { if (!IsDisposed) ShowError("Gravação: " + ex.Message); }
            if (!IsDisposed) RefreshRunningState();
        }

        private void RefreshRunningState()
        {
            bool active = engine.IsRunning;
            inputs.Enabled = outputs.Enabled = driver.Enabled = latency.Enabled = channel.Enabled = !active && !audioStarting;
            record.Enabled = !audioStarting;
            connect.Text = audioStarting ? "Cancelar teste" : active ? "Encerrar áudio" : "Cantar com afinação";
            connect.AccessibleName = connect.Text;
            ((StudioButton)connect).Primary = !active; connect.Invalidate();
            record.Text = engine.IsRecording ? "■  Parar gravação" : "●  Gravar";
            record.AccessibleName = record.Text;
            status.Text = audioStarting ? "TESTANDO DISPOSITIVOS" : active ? "●  ÁUDIO ATIVO · WASAPI" : "●  ÁUDIO DESATIVADO";
            status.ForeColor = active ? Mint : Muted;
            RefreshRecordingLocation();
        }

        private void SettingsChanged(object sender, EventArgs e) { if (!updating) PublishSettings(); }

        private void PublishSettings()
        {
            if (sliders.Count < 16) return;
            DspSettings s = settings.Clone();
            s.AutoTuneEnabled = tune.Checked; s.RootNote = Math.Max(0, key.SelectedIndex); s.Scale = (PitchScale)Math.Max(0, scale.SelectedIndex);
            s.TuneAmount = Val("tune") / 100.0; s.RetuneMs = Val("retune");
            s.InputGainDb = Val("input"); s.OutputGainDb = Val("output");
            s.GateEnabled = gate.Checked; s.GateThresholdDb = Val("gate");
            s.HighPassEnabled = highPass.Checked; s.HighPassHz = 80;
            s.CompressorEnabled = compressor.Checked; s.CompressorThresholdDb = Val("comp"); s.CompressorRatio = Val("ratio") / 10;
            s.LowDb = Val("low"); s.PresenceDb = Val("presence"); s.AirDb = Val("air");
            s.Saturation = Val("saturation") / 100;
            s.DelayMix = Val("delay") / 100; s.DelayMs = Val("delaytime"); s.DelayFeedback = Val("feedback") / 100; s.ReverbMix = Val("reverb") / 100;
            settings = s; engine.Settings = s;
            engine.MonitorLevel = (float)(Val("monitor") / 100);
        }

        private double Val(string name) { return sliders[name].Value; }

        private void ApplyPreset(string name)
        {
            updating = true;
            try
            {
                foreach (KeyValuePair<string, StudioSlider> row in sliders) if (row.Key != "monitor") row.Value.Value = row.Value.DefaultValue;
                tune.Checked = false; gate.Checked = true; compressor.Checked = true; highPass.Checked = true;
                sliders["tune"].Value = 75; sliders["retune"].Value = 45;
                if (name == "Ao vivo") { tune.Checked = true; Set("tune", 100); Set("retune", 12); Set("reverb", 0); Set("delay", 0); Set("saturation", 0); } else if (name == "Limpo") { gate.Checked = false; compressor.Checked = false; highPass.Checked = false; Set("presence", 0); Set("air", 0); Set("saturation", 0); Set("reverb", 0); }
                else if (name == "Natural") { Set("comp", -18); Set("ratio", 25); Set("reverb", 8); }
                else if (name == "Pop") { tune.Checked = true; Set("tune", 75); Set("retune", 50); Set("comp", -22); Set("ratio", 35); Set("presence", 3); Set("air", 3); Set("delay", 9); Set("delaytime", 270); Set("reverb", 12); }
                else if (name == "Trap") { tune.Checked = true; Set("tune", 100); Set("retune", 0); Set("comp", -24); Set("ratio", 40); Set("saturation", 10); Set("delay", 15); Set("delaytime", 330); Set("reverb", 11); }
                else if (name == "Ambiente") { Set("comp", -20); Set("ratio", 25); Set("delay", 24); Set("delaytime", 420); Set("feedback", 38); Set("reverb", 35); Set("air", 4); }
                preset.SelectedItem = name;
            }
            finally { updating = false; }
            PublishSettings();
        }

        private void Set(string name, int value) { sliders[name].Value = value; }

        private void UpdateStatus(object sender, EventArgs e)
        {
            VoiceProcessor dsp = engine.Processor;
            bool active = engine.IsRunning;
            double inputPeak = active && dsp != null ? dsp.InputPeak : 0;
            double outputPeak = active && dsp != null ? dsp.OutputPeak : 0;
            inputMeter.Level = inputPeak; outputMeter.Level = outputPeak;
            if (active && dsp != null && dsp.Confidence >= .65 && dsp.PitchHz > 50)
            {
                int midi = dsp.TargetMidiNote;
                pitch.Text = NoteName(midi);
                pitchDetail.Text = dsp.PitchHz.ToString("0", CultureInfo.InvariantCulture) + " Hz · " + dsp.Cents.ToString("+0;-0;0") + " cents";
                pitchMeter.Cents = dsp.Cents; pitchMeter.HasPitch = true;
            }
            else { pitch.Text = "—"; pitchDetail.Text = "Aguardando voz"; pitchMeter.HasPitch = false; }
            pitchMeter.Invalidate(); history.Push(pitchMeter.HasPitch ? dsp.Cents : double.NaN);
            if (engine.IsRecording && engine.SampleRate > 0)
            {
                TimeSpan time = TimeSpan.FromSeconds((double)engine.RecordedFrames / engine.SampleRate);
                recordTime.Text = ((int)time.TotalMinutes).ToString("00") + ":" + time.Seconds.ToString("00");
            }
            health.Text = active ? string.Format(CultureInfo.InvariantCulture, "{0} Hz · captura {1:0.#} ms · saída solicitada {2:0.#} ms · fila {3:0.#} ms · CPU/bloco {4:0.#} ms · falhas {5}", engine.SampleRate, engine.CaptureBufferMs, engine.PlaybackBufferMs, 1000.0 * engine.QueueSamples / engine.SampleRate, engine.ProcessingMs, engine.Dropouts) : "Limitador ativo · WAV de 24 bits · monitoração independente da gravação";
            if (active) health.Text = string.Format("{0} · saída {1:0.#} ms · captura {2:0.#} ms · fila {3:0.#} ms · interrupções {4}", engine.OutputExclusive ? "Exclusivo" : "Compartilhado", engine.NegotiatedPlaybackBufferMs, engine.CaptureBufferMs, engine.QueueSamples * 1000.0 / engine.SampleRate, engine.Dropouts); if (active && dsp != null && dsp.LatencySamples > 0) health.Text += " · afinação +" + (1000.0 * dsp.LatencySamples / engine.SampleRate).ToString("0") + " ms";
            if (connect.Text == "Encerrar áudio" && !active) RefreshRunningState();
            CheckAutomaticStability();
            RefreshRecordingLocation();
        }

        private static string NoteName(int midi)
        {
            string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
            return names[((midi % 12) + 12) % 12] + (midi / 12 - 1);
        }

        private void OnAudioError(string message)
        {
            if (IsDisposed || !IsHandleCreated) return;
            long failedSession = engine.SessionId;
            BeginInvoke((Action)delegate
            {
                if (IsDisposed || engine.SessionId != failedSession) return;
                info.Text = message;
                info.ForeColor = Color.FromArgb(255, 154, 154);
                session.Text = engine.IsRunning ? "Confira o aviso da sessão" : "Áudio interrompido · confira dispositivos e buffer";
                RefreshRunningState();
            });
        }

        private void ShowError(string message)
        {
            info.Text = message; info.ForeColor = Color.FromArgb(255, 154, 154);
            MessageBox.Show(this, message, "SONORA • verifique o áudio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (audioStarting) { closeAfterCalibration = true; calibrationCancellation.Cancel(); e.Cancel = true; return; }
            timer.Stop(); engine.Dispose(); timer.Dispose();
        }

        private StudioSlider AddSlider(string id, string label, int min, int max, int value, string unit, double displayScale = 1)
        {
            StudioSlider row = new StudioSlider(label, min, max, value, unit, displayScale);
            row.Dock = DockStyle.Fill; row.Margin = new Padding(3, 0, 7, 0);
            row.ValueChanged += SettingsChanged;
            sliders.Add(id, row); return row;
        }

        private static Panel CardPanel(string title, string subtitle, int height)
        {
            StudioCard p = new StudioCard { Padding = Padding.Empty, Width = 630, Height = height, BackColor = Card, Margin = new Padding(0, 0, 0, 12) };
            Label t = TextLabel(title, 14, FontStyle.Bold, Ink); t.Location = new Point(16, 8); t.Size = new Size(310, 29);
            Label s = TextLabel(subtitle, 8, FontStyle.Regular, Muted); s.Location = new Point(16, 37); s.Size = new Size(p.Width - 32, 17); s.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            p.Controls.Add(t); p.Controls.Add(s); return p;
        }

        private static void PlaceField(Panel p, string label, Control control, int y)
        {
            Panel f = Field(label, control); f.Dock = DockStyle.None; f.Location = new Point(16, y); f.Size = new Size(p.Width - 32, 54); f.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(f);
        }

        private static Panel Field(string label, Control control)
        {
            Panel f = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), Height = 56 };
            Label l = TextLabel(label, 7.5F, FontStyle.Bold, Muted); l.Dock = DockStyle.Top; l.Height = 22;
            control.Dock = DockStyle.Bottom; control.Height = 30;
            f.Controls.Add(control); f.Controls.Add(l); return f;
        }

        private static TableLayoutPanel TwoColumns()
        {
            TableLayoutPanel p = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Margin = new Padding(0), Padding = new Padding(0) };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); return p;
        }

        private static FlowLayoutPanel Column()
        {
            FlowLayoutPanel p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(0, 0, 8, 0) };
            p.SizeChanged += delegate { foreach (Control c in p.Controls) c.Width = Math.Max(100, p.ClientSize.Width - 25); };
            return p;
        }

        private static void AddCard(FlowLayoutPanel column, Panel panel) { column.Controls.Add(panel); panel.Width = Math.Max(100, column.ClientSize.Width - 25); }

        private static ComboBox Combo(string accessible)
        {
            return new StudioCombo(accessible) { BackColor = Inset, ForeColor = Ink };
        }

        private static CheckBox Check(string text, bool selected)
        {
            return new StudioSwitch(text, selected);
        }

        private static Button ActionButton(string text, Color bg, Color fg, int width)
        {
            Button b = new StudioButton(text) { Width = width };
            b.FlatAppearance.BorderSize = 0; return b;
        }

        private static Label TextLabel(string text, float size, FontStyle style, Color color)
        {
            return new Label { Tag = color == Muted ? "muted" : color == Mint ? "accent" : "text", Text = text, Font = new Font("Segoe UI", size, style), ForeColor = color, AutoSize = false, BackColor = Color.Transparent };
        }

    }
}


