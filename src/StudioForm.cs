using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace Sonora
{
    public sealed class StudioForm : Form
    {
        private static readonly Color Bg = Color.FromArgb(14, 19, 28);
        private static readonly Color Card = Color.FromArgb(24, 32, 45);
        private static readonly Color Inset = Color.FromArgb(32, 43, 59);
        private static readonly Color Ink = Color.FromArgb(237, 242, 247);
        private static readonly Color Muted = Color.FromArgb(157, 173, 191);
        private static readonly Color Mint = Color.FromArgb(72, 224, 181);
        private readonly AudioEngine engine = new AudioEngine();
        private DspSettings settings = new DspSettings();
        private readonly Dictionary<string, SliderRow> sliders = new Dictionary<string, SliderRow>();
        private ComboBox inputs, outputs, driver, latency, channel, preset, key, scale;
        private Button connect, record, folderButton;
        private CheckBox monitor, tune, gate, highPass, compressor;
        private Label status, session, pitch, pitchDetail, health, info, recordTime;
        private LevelMeter inputMeter, outputMeter;
        private PitchMeter pitchMeter;
        private readonly Timer timer = new Timer();
        private bool updating;
        private string recordingFolder;

        public StudioForm()
        {
            Text = "SONORA • Voice Studio";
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
            recordingFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SONORA", "Gravacoes");
            BuildLayout();
            engine.Error += OnAudioError;
            LoadDevices();
            ApplyPreset("Natural");
            timer.Interval = 60;
            timer.Tick += UpdateStatus;
            timer.Start();
            FormClosing += OnClosing;
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(22, 18, 22, 12);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            Controls.Add(root);

            Panel header = new Panel { Dock = DockStyle.Fill };
            Label brand = TextLabel("SONORA", 25, FontStyle.Bold, Ink);
            brand.Location = new Point(0, 0); brand.Size = new Size(220, 41);
            Label tagline = TextLabel("VOICE STUDIO  /  sua voz, em primeiro plano", 9, FontStyle.Regular, Muted);
            tagline.Location = new Point(2, 44); tagline.Size = new Size(370, 22);
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 390, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0), WrapContents = false };
            record = ActionButton("●  Gravar", Color.FromArgb(194, 63, 83), Ink, 148);
            record.Click += ToggleRecording;
            connect = ActionButton("Ativar áudio", Mint, Bg, 174);
            connect.Click += ToggleAudio;
            actions.Controls.Add(record); actions.Controls.Add(connect);
            header.Controls.Add(brand); header.Controls.Add(tagline); header.Controls.Add(actions);
            root.Controls.Add(header, 0, 0);

            Panel bar = new Panel { Dock = DockStyle.Fill };
            status = TextLabel("●  ÁUDIO DESATIVADO", 9, FontStyle.Bold, Muted);
            status.Location = new Point(0, 9); status.Size = new Size(265, 24);
            FlowLayoutPanel presetBar = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 330, WrapContents = false };
            Label presetLabel = TextLabel("PRESET", 8, FontStyle.Bold, Muted); presetLabel.Margin = new Padding(0, 11, 14, 0); presetLabel.Size = new Size(55, 18);
            preset = Combo("Preset de voz"); preset.Width = 240;
            preset.Items.AddRange(new object[] { "Limpo", "Natural", "Pop", "Trap", "Ambiente" });
            preset.SelectedIndexChanged += delegate { if (!updating && preset.SelectedItem != null) ApplyPreset(preset.SelectedItem.ToString()); };
            presetBar.Controls.Add(presetLabel); presetBar.Controls.Add(preset);
            bar.Controls.Add(status); bar.Controls.Add(presetBar); root.Controls.Add(bar, 0, 1);

            TableLayoutPanel body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
            FlowLayoutPanel left = Column();
            left.Margin = new Padding(0, 0, 14, 0);
            FlowLayoutPanel right = Column();
            right.Margin = new Padding(0);
            body.Controls.Add(left, 0, 0); body.Controls.Add(right, 1, 0);
            AddCard(left, BuildDevices());
            AddCard(left, BuildMonitor());
            AddCard(left, BuildRecording());
            AddCard(right, BuildTune());
            AddCard(right, BuildDynamics());
            AddCard(right, BuildTone());
            AddCard(right, BuildSpace());
            root.Controls.Add(body, 0, 2);

            info = TextLabel("Use fones com fio. Ative o áudio, ajuste o ganho e habilite a monitoração para ouvir os efeitos.", 9, FontStyle.Regular, Muted);
            Panel footer = new Panel { Dock = DockStyle.Fill };
            health.Dock = DockStyle.Top; health.Height = 25; health.TextAlign = ContentAlignment.MiddleLeft;
            info.Dock = DockStyle.Bottom; info.Height = 34; info.TextAlign = ContentAlignment.MiddleLeft;
            footer.Controls.Add(health); footer.Controls.Add(info);
            root.Controls.Add(footer, 0, 3);
        }

        private Panel BuildDevices()
        {
            Panel p = CardPanel("01  /  CONEXÕES", "WASAPI • áudio local", 326);
            inputs = Combo("Microfone de entrada"); outputs = Combo("Dispositivo de saída");
            PlaceField(p, "ENTRADA · MICROFONE", inputs, 56);
            PlaceField(p, "SAÍDA · FONES", outputs, 115);
            TableLayoutPanel options = TwoColumns(); options.Location = new Point(16, 174); options.Height = 59; options.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; options.Width = p.Width - 32;
            driver = Combo("Modo da saída WASAPI"); driver.Items.AddRange(new object[] { "Saída compartilhada", "Saída exclusiva" }); driver.SelectedIndex = 0;
            latency = Combo("Buffer solicitado em milissegundos"); latency.Items.AddRange(new object[] { "10 ms", "20 ms", "40 ms" }); latency.SelectedIndex = 1;
            options.Controls.Add(Field("DRIVER", driver), 0, 0); options.Controls.Add(Field("BUFFER SOLICITADO", latency), 1, 0); p.Controls.Add(options);
            TableLayoutPanel bottom = TwoColumns(); bottom.Location = new Point(16, 239); bottom.Height = 62; bottom.Width = p.Width - 32; bottom.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            channel = Combo("Canal físico do microfone"); channel.Items.AddRange(new object[] { "Canal 1 / mono", "Canal 2" }); channel.SelectedIndex = 0;
            Button refresh = ActionButton("Atualizar dispositivos", Inset, Ink, 150); refresh.Dock = DockStyle.Bottom; refresh.Height = 31; refresh.Margin = new Padding(5, 20, 0, 0); refresh.Click += delegate { LoadDevices(); };
            bottom.Controls.Add(Field("CANAL DE ENTRADA", channel), 0, 0); bottom.Controls.Add(refresh, 1, 0); p.Controls.Add(bottom);
            return p;
        }

        private Panel BuildMonitor()
        {
            Panel p = CardPanel("02  /  MONITORAÇÃO", "Retorno processado", 215);
            monitor = Check("Ouvir minha voz com efeitos", false);
            monitor.Location = new Point(16, 56); monitor.Width = 300;
            monitor.CheckedChanged += delegate { engine.Monitoring = monitor.Checked; };
            p.Controls.Add(monitor);
            inputMeter = new LevelMeter("ENTRADA"); outputMeter = new LevelMeter("SAÍDA");
            inputMeter.Location = new Point(16, 91); inputMeter.Width = p.Width - 32; inputMeter.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            outputMeter.Location = new Point(16, 131); outputMeter.Width = p.Width - 32; outputMeter.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            p.Controls.Add(inputMeter); p.Controls.Add(outputMeter);
            Label hint = TextLabel("Desative Direct Monitor e “Escutar dispositivo”\nno Windows para evitar retorno duplicado.", 8, FontStyle.Regular, Muted);
            hint.Location = new Point(16, 173); hint.Size = new Size(p.Width - 32, 34); hint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(hint);
            return p;
        }

        private Panel BuildRecording()
        {
            Panel p = CardPanel("03  /  SESSÃO", "WAV • original + processado", 177);
            recordTime = TextLabel("00:00", 25, FontStyle.Bold, Ink); recordTime.Location = new Point(15, 52); recordTime.Size = new Size(130, 44);
            session = TextLabel("Pronto para gravar", 9, FontStyle.Regular, Muted); session.Location = new Point(16, 101); session.Size = new Size(p.Width - 32, 24); session.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            folderButton = ActionButton("Abrir gravações", Inset, Ink, 151); folderButton.Location = new Point(16, 132); folderButton.Height = 31;
            folderButton.Click += delegate { try { Directory.CreateDirectory(recordingFolder); Process.Start("explorer.exe", recordingFolder); } catch (Exception ex) { ShowError(ex.Message); } };
            Button choose = ActionButton("Pasta…", Inset, Ink, 93); choose.Location = new Point(176, 132); choose.Height = 31;
            choose.Click += delegate { using (FolderBrowserDialog d = new FolderBrowserDialog()) { d.Description = "Escolha onde salvar as duas faixas WAV"; d.SelectedPath = recordingFolder; if (d.ShowDialog(this) == DialogResult.OK) recordingFolder = d.SelectedPath; } };
            p.Controls.Add(recordTime); p.Controls.Add(session); p.Controls.Add(folderButton); p.Controls.Add(choose);
            return p;
        }

        private Panel BuildTune()
        {
            Panel p = CardPanel("AFINAÇÃO NATIVA", "Correção em tempo real", 274);
            tune = Check("Correção de afinação", false); tune.Location = new Point(16, 53); tune.Width = 210; tune.CheckedChanged += SettingsChanged; p.Controls.Add(tune);
            pitch = TextLabel("—", 27, FontStyle.Bold, Mint); pitch.Location = new Point(410, 43); pitch.Size = new Size(105, 45); pitch.Anchor = AnchorStyles.Top | AnchorStyles.Right; p.Controls.Add(pitch);
            pitchDetail = TextLabel("Aguardando voz", 8, FontStyle.Regular, Muted); pitchDetail.Location = new Point(468, 88); pitchDetail.Width = 145; pitchDetail.Anchor = AnchorStyles.Top | AnchorStyles.Right; pitchDetail.TextAlign = ContentAlignment.MiddleRight; p.Controls.Add(pitchDetail);
            key = Combo("Tônica da música"); key.Items.AddRange(new object[] { "Dó (C)", "Dó♯ (C#)", "Ré (D)", "Ré♯ (D#)", "Mi (E)", "Fá (F)", "Fá♯ (F#)", "Sol (G)", "Sol♯ (G#)", "Lá (A)", "Lá♯ (A#)", "Si (B)" }); key.SelectedIndex = 0;
            scale = Combo("Escala de correção"); scale.Items.AddRange(new object[] { "Cromática", "Maior", "Menor natural" }); scale.SelectedIndex = 0;
            key.SelectedIndexChanged += SettingsChanged; scale.SelectedIndexChanged += SettingsChanged;
            TableLayoutPanel choices = TwoColumns(); choices.Location = new Point(16, 94); choices.Width = 350; choices.Height = 59; choices.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            choices.Controls.Add(Field("TOM", key), 0, 0); choices.Controls.Add(Field("ESCALA", scale), 1, 0); p.Controls.Add(choices);
            TableLayoutPanel rows = TwoColumns(); rows.Location = new Point(12, 159); rows.Size = new Size(p.Width - 24, 67); rows.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            rows.Controls.Add(AddSlider("tune", "Intensidade", 0, 100, 75, "%"), 0, 0); rows.Controls.Add(AddSlider("retune", "Resposta", 0, 200, 45, " ms"), 1, 0); p.Controls.Add(rows);
            pitchMeter = new PitchMeter(); pitchMeter.Location = new Point(18, 234); pitchMeter.Size = new Size(p.Width - 36, 26); pitchMeter.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(pitchMeter);
            return p;
        }

        private Panel BuildDynamics()
        {
            Panel p = CardPanel("DINÂMICA", "Voz estável, sem sobrecarga", 235);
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
            Panel p = CardPanel("COR DA VOZ", "Filtro e equalização", 235);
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
            Panel p = CardPanel("ESPAÇO E SAÍDA", "Delay, reverb e proteção de picos", 294);
            TableLayoutPanel grid = TwoColumns(); grid.Location = new Point(12, 57); grid.Size = new Size(p.Width - 24, 204); grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; grid.RowCount = 3;
            for (int i = 0; i < 3; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333F));
            grid.Controls.Add(AddSlider("delay", "Delay · mistura", 0, 50, 0, "%"), 0, 0);
            grid.Controls.Add(AddSlider("delaytime", "Tempo do delay", 60, 700, 250, " ms"), 1, 0);
            grid.Controls.Add(AddSlider("feedback", "Repetições do delay", 0, 75, 20, "%"), 0, 1);
            grid.Controls.Add(AddSlider("reverb", "Reverb · mistura", 0, 50, 8, "%"), 1, 1);
            grid.Controls.Add(AddSlider("output", "Ganho de saída", -30, 6, -3, " dB"), 0, 2);
            SliderRow volume = AddSlider("monitor", "Volume dos fones", 0, 100, 65, "%"); grid.Controls.Add(volume, 1, 2);
            p.Controls.Add(grid);
            health = TextLabel("Limitador ativo · arquivos gravados antes do volume dos fones", 8, FontStyle.Regular, Muted); health.Location = new Point(16, 264); health.Size = new Size(p.Width - 32, 22); health.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(health);
            return p;
        }

        private void LoadDevices()
        {
            if (engine.IsRunning) { info.Text = "Desative o áudio antes de atualizar os dispositivos."; return; }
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

        private void ToggleAudio(object sender, EventArgs e)
        {
            try
            {
                if (engine.IsRunning) { engine.Stop(); session.Text = "Sessão encerrada · WAV salvo ao parar"; }
                else StartAudio();
            }
            catch (Exception ex) { ShowError(ex.Message); }
            RefreshRunningState();
        }

        private void StartAudio()
        {
            if (inputs.SelectedItem == null || outputs.SelectedItem == null) throw new InvalidOperationException("Selecione um microfone e uma saída de áudio disponíveis.");
            engine.Monitoring = monitor.Checked;
            PublishSettings();
            int requested = latency.SelectedIndex == 0 ? 10 : latency.SelectedIndex == 1 ? 20 : 40;
            engine.Start(((AudioDevice)inputs.SelectedItem).Id, ((AudioDevice)outputs.SelectedItem).Id, requested, driver.SelectedIndex == 1, channel.SelectedIndex);
            info.Text = "Áudio ativo. Monitoração é independente da gravação; o retorno usa somente a cadeia processada.";
        }

        private void ToggleRecording(object sender, EventArgs e)
        {
            try
            {
                if (engine.IsRecording) { engine.StopRecording(); session.Text = "Original e processado salvos"; info.Text = engine.LastRecording; }
                else { if (!engine.IsRunning) StartAudio(); engine.StartRecording(recordingFolder); session.Text = "● Gravando original + processado"; }
            }
            catch (Exception ex) { ShowError("Gravação: " + ex.Message); }
            RefreshRunningState();
        }

        private void RefreshRunningState()
        {
            bool active = engine.IsRunning;
            inputs.Enabled = outputs.Enabled = driver.Enabled = latency.Enabled = channel.Enabled = !active;
            connect.Text = active ? "Desativar áudio" : "Ativar áudio";
            connect.AccessibleName = connect.Text;
            connect.BackColor = active ? Inset : Mint; connect.ForeColor = active ? Ink : Bg;
            record.Text = engine.IsRecording ? "■  Parar gravação" : "●  Gravar";
            record.AccessibleName = record.Text;
            status.Text = active ? "●  ÁUDIO ATIVO · WASAPI" : "●  ÁUDIO DESATIVADO";
            status.ForeColor = active ? Mint : Muted;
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
                foreach (KeyValuePair<string, SliderRow> row in sliders) row.Value.Value = row.Value.DefaultValue;
                tune.Checked = false; gate.Checked = true; compressor.Checked = true; highPass.Checked = true;
                sliders["tune"].Value = 75; sliders["retune"].Value = 45; scale.SelectedIndex = 0;
                if (name == "Limpo") { gate.Checked = false; compressor.Checked = false; highPass.Checked = false; Set("presence", 0); Set("air", 0); Set("saturation", 0); Set("reverb", 0); }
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
                int midi = (int)Math.Round(69 + 12 * Math.Log(dsp.PitchHz / 440, 2));
                pitch.Text = NoteName(midi);
                pitchDetail.Text = dsp.PitchHz.ToString("0", CultureInfo.InvariantCulture) + " Hz · " + dsp.Cents.ToString("+0;-0;0") + " cents";
                pitchMeter.Cents = dsp.Cents; pitchMeter.HasPitch = true;
            }
            else { pitch.Text = "—"; pitchDetail.Text = "Aguardando voz"; pitchMeter.HasPitch = false; }
            pitchMeter.Invalidate();
            if (engine.IsRecording && engine.SampleRate > 0)
            {
                TimeSpan time = TimeSpan.FromSeconds((double)engine.RecordedFrames / engine.SampleRate);
                recordTime.Text = ((int)time.TotalMinutes).ToString("00") + ":" + time.Seconds.ToString("00");
            }
            health.Text = active ? string.Format(CultureInfo.InvariantCulture, "{0} Hz · captura {1:0.#} ms · saída solicitada {2:0.#} ms · fila {3:0.#} ms · CPU/bloco {4:0.#} ms · falhas {5}", engine.SampleRate, engine.CaptureBufferMs, engine.PlaybackBufferMs, 1000.0 * engine.QueueSamples / engine.SampleRate, engine.ProcessingMs, engine.Dropouts) : "Limitador ativo · WAV de 24 bits · monitoração independente da gravação";
            if (active && dsp != null && dsp.LatencySamples > 0) health.Text += " · afinação +" + (1000.0 * dsp.LatencySamples / engine.SampleRate).ToString("0") + " ms";
            if (connect.Text == "Desativar áudio" && !active) RefreshRunningState();
        }

        private static string NoteName(int midi)
        {
            string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
            return names[((midi % 12) + 12) % 12] + (midi / 12 - 1);
        }

        private void OnAudioError(string message)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke((Action)delegate { engine.Stop(); info.Text = message; info.ForeColor = Color.FromArgb(255, 154, 154); session.Text = "Áudio interrompido · confira dispositivos e buffer"; RefreshRunningState(); });
        }

        private void ShowError(string message)
        {
            info.Text = message; info.ForeColor = Color.FromArgb(255, 154, 154);
            MessageBox.Show(this, message, "SONORA • verifique o áudio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            timer.Stop(); engine.Dispose(); timer.Dispose();
        }

        private SliderRow AddSlider(string id, string label, int min, int max, int value, string unit, double displayScale = 1)
        {
            SliderRow row = new SliderRow(label, min, max, value, unit, displayScale);
            row.Dock = DockStyle.Fill; row.Margin = new Padding(3, 0, 7, 0);
            row.Changed += SettingsChanged;
            sliders.Add(id, row); return row;
        }

        private static Panel CardPanel(string title, string subtitle, int height)
        {
            RoundedPanel p = new RoundedPanel { Width = 630, Height = height, BackColor = Card, Margin = new Padding(0, 0, 0, 12) };
            Label t = TextLabel(title, 9, FontStyle.Bold, Ink); t.Location = new Point(16, 13); t.Size = new Size(250, 20);
            Label s = TextLabel(subtitle, 8, FontStyle.Regular, Muted); s.Location = new Point(16, 33); s.Size = new Size(p.Width - 32, 17); s.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            p.Controls.Add(t); p.Controls.Add(s); return p;
        }

        private static void PlaceField(Panel p, string label, Control control, int y)
        {
            Panel f = Field(label, control); f.Location = new Point(16, y); f.Size = new Size(p.Width - 32, 54); f.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(f);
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
            return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Inset, ForeColor = Ink, FlatStyle = FlatStyle.Flat, IntegralHeight = true, MaxDropDownItems = 12, Font = new Font("Segoe UI", 9), AccessibleName = accessible };
        }

        private static CheckBox Check(string text, bool selected)
        {
            return new CheckBox { Text = text, Checked = selected, ForeColor = Ink, BackColor = Card, FlatStyle = FlatStyle.Flat, Height = 26, Font = new Font("Segoe UI", 9), AccessibleName = text };
        }

        private static Button ActionButton(string text, Color bg, Color fg, int width)
        {
            Button b = new Button { Text = text, Width = width, Height = 42, BackColor = bg, ForeColor = fg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 9, FontStyle.Bold), Margin = new Padding(8, 0, 0, 0), AccessibleName = text };
            b.FlatAppearance.BorderSize = 0; return b;
        }

        private static Label TextLabel(string text, float size, FontStyle style, Color color)
        {
            return new Label { Text = text, Font = new Font("Segoe UI", size, style), ForeColor = color, AutoSize = false, BackColor = Color.Transparent };
        }

        private sealed class SliderRow : UserControl
        {
            private readonly TrackBar track;
            private readonly Label valueLabel;
            private readonly string unit;
            private readonly double displayScale;
            public event EventHandler Changed;
            public int DefaultValue { get; private set; }
            public int Value { get { return track.Value; } set { track.Value = Math.Max(track.Minimum, Math.Min(track.Maximum, value)); } }
            public SliderRow(string label, int min, int max, int value, string unit, double scale)
            {
                BackColor = Card; Width = 270; Height = 66; this.unit = unit; this.displayScale = scale; DefaultValue = value;
                Label title = TextLabel(label, 9, FontStyle.Regular, Muted); title.Location = new Point(1, 0); title.Size = new Size(170, 23);
                valueLabel = TextLabel("", 9, FontStyle.Bold, Ink); valueLabel.Location = new Point(177, 0); valueLabel.Size = new Size(80, 23); valueLabel.TextAlign = ContentAlignment.TopRight; valueLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                track = new ParameterTrackBar { Minimum = min, Maximum = max, Value = value, TickStyle = TickStyle.None, AutoSize = false, Height = 30, BackColor = Card, AccessibleName = label, LargeChange = Math.Max(1, (max - min) / 10) };
                track.Location = new Point(-5, 25); track.Size = new Size(270, 30); track.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                track.ValueChanged += delegate { UpdateLabel(); if (Changed != null) Changed(this, EventArgs.Empty); };
                Controls.Add(title); Controls.Add(valueLabel); Controls.Add(track);
                valueLabel.BackColor = Card;
                Resize += delegate { title.Width = Math.Max(10, Width - 94); valueLabel.SetBounds(Math.Max(0, Width - 84), 0, 80, 23); };
                valueLabel.BringToFront();
                UpdateLabel();
            }
            private void UpdateLabel() { valueLabel.Text = (track.Value * displayScale).ToString(displayScale < 1 ? "0.0" : "0", CultureInfo.InvariantCulture) + unit; }
        }

        // Scrolling the rack must not accidentally change a vocal parameter.
        private sealed class ParameterTrackBar : TrackBar
        {
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                var handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
                Control ancestor = Parent;
                while (ancestor != null)
                {
                    var column = ancestor as FlowLayoutPanel;
                    if (column != null && column.AutoScroll)
                    {
                        column.AutoScrollPosition = new Point(0, Math.Max(0, -column.AutoScrollPosition.Y - e.Delta));
                        return;
                    }
                    ancestor = ancestor.Parent;
                }
            }
        }

        private sealed class RoundedPanel : Panel
        {
            public RoundedPanel() { DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = ClientRectangle; r.Width--; r.Height--;
                using (GraphicsPath path = new GraphicsPath())
                {
                    const int d = 16; path.AddArc(0, 0, d, d, 180, 90); path.AddArc(r.Right - d, 0, d, d, 270, 90); path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(0, r.Bottom - d, d, d, 90, 90); path.CloseFigure();
                    using (Pen pen = new Pen(Color.FromArgb(42, 54, 72))) e.Graphics.DrawPath(pen, path);
                }
                base.OnPaint(e);
            }
        }

        private sealed class LevelMeter : Control
        {
            private readonly string caption;
            private double level;
            private DateTime clipUntil = DateTime.MinValue;
            public double Level { set { level = value; if (value >= .98) clipUntil = DateTime.UtcNow.AddSeconds(1); Invalidate(); } }
            public LevelMeter(string caption) { this.caption = caption; Height = 37; DoubleBuffered = true; AccessibleName = "Medidor de " + caption.ToLowerInvariant(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                double db = 20 * Math.Log10(Math.Max(.00001, level));
                using (SolidBrush muted = new SolidBrush(Muted))
                using (Font captionFont = new Font("Segoe UI", 7.5F, FontStyle.Bold)) e.Graphics.DrawString(caption, captionFont, muted, 0, 0);
                string text = level < .0001 ? "−∞ dB" : db.ToString("0.0") + " dB";
                using (SolidBrush brush = new SolidBrush(DateTime.UtcNow < clipUntil ? Color.FromArgb(255, 115, 115) : Ink))
                { SizeF textSize = e.Graphics.MeasureString(text, Font); e.Graphics.DrawString(text, Font, brush, Width - textSize.Width, -2); }
                Rectangle bar = new Rectangle(0, 23, Math.Max(1, Width), 7);
                using (SolidBrush b = new SolidBrush(Inset)) e.Graphics.FillRectangle(b, bar);
                int width = (int)(Width * Math.Max(0, Math.Min(1, (db + 60) / 60)));
                if (width > 0) using (SolidBrush b = new SolidBrush(db > -3 ? Color.FromArgb(255, 170, 103) : Mint)) e.Graphics.FillRectangle(b, 0, 23, width, 7);
            }
        }

        private sealed class PitchMeter : Control
        {
            public double Cents; public bool HasPitch;
            public PitchMeter() { DoubleBuffered = true; AccessibleName = "Desvio da afinação em cents"; }
            protected override void OnPaint(PaintEventArgs e)
            {
                int center = Width / 2;
                using (Pen p = new Pen(Inset, 3)) e.Graphics.DrawLine(p, 0, 11, Width, 11);
                using (Pen p = new Pen(Muted)) { e.Graphics.DrawLine(p, center, 1, center, 22); e.Graphics.DrawLine(p, 1, 6, 1, 17); e.Graphics.DrawLine(p, Width - 1, 6, Width - 1, 17); }
                if (HasPitch)
                {
                    float x = (float)(center + Math.Max(-50, Math.Min(50, Cents)) / 50 * (center - 6));
                    using (SolidBrush b = new SolidBrush(Math.Abs(Cents) < 10 ? Mint : Color.FromArgb(255, 186, 102))) e.Graphics.FillEllipse(b, x - 4, 7, 8, 8);
                }
            }
        }
    }
}
