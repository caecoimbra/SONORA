using System;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
namespace Sonora
{
    public sealed partial class StudioForm
    {
        private readonly List<Control> pages = new List<Control>();
        private readonly List<StudioButton> navigation = new List<StudioButton>();
        private readonly int[] bufferOptions = { 0, 3, 5, 10, 20, 40, 80 };

        private void BuildLayout()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24,16,24,10), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            Controls.Add(root);
            var header = new Panel { Dock = DockStyle.Fill };
            var brand = TextLabel("SONORA", 24, FontStyle.Bold, Ink);
            brand.Location = new Point(50,3); brand.Size = new Size(185,48);
            var mark = new PictureBox { Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(40,40), Location = new Point(0,6) };
            header.Controls.Add(mark); header.Controls.Add(brand);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 368, FlowDirection = FlowDirection.RightToLeft };
            connect = new StudioButton("Cantar com afinação") { Width = 185, Primary = true };
            record = new StudioButton("●  Gravar") { Width = 138, Danger = true };
            connect.Click += ToggleAudio; record.Click += ToggleRecording;
            actions.Controls.Add(connect); actions.Controls.Add(record); header.Controls.Add(actions);
            root.Controls.Add(header,0,0);
            var nav = new FlowLayoutPanel { Dock = DockStyle.Fill };
            var host = new Panel { Dock = DockStyle.Fill };
            root.Controls.Add(nav,0,1); root.Controls.Add(host,0,2);

            FlowLayoutPanel voice, returns;
            var studio = Columns(60, out voice, out returns);
            AddCard(voice, BuildTune()); AddCard(voice, BuildPreset());
            AddCard(returns, BuildMonitor()); AddCard(returns, BuildRecording());

            FlowLayoutPanel dynamics, space;
            var effects = Columns(50, out dynamics, out space);
            AddCard(dynamics, BuildDynamics()); AddCard(dynamics, BuildTone()); AddCard(space, BuildSpace());
            var sound = Column(); AddCard(sound, BuildDevices());
            var appearance = Column(); AddCard(appearance, BuildAppearance());
            pages.Add(studio); pages.Add(effects); pages.Add(sound); pages.Add(appearance);
            string[] names = { "Estúdio", "Efeitos", "Áudio", "Aparência" };
            for (int i = 0; i < names.Length; i++)
            {
                int page = i; host.Controls.Add(pages[i]);
                var button = new StudioButton(names[i]) { Width = 112 };
                button.Click += delegate { SelectPage(page); };
                nav.Controls.Add(button); navigation.Add(button);
            }
            status = TextLabel("",10,FontStyle.Bold,Mint);
            status.Dock = DockStyle.Right; status.Width = 185; status.TextAlign = ContentAlignment.MiddleRight;
            var footer = new Panel { Dock = DockStyle.Fill };
            info = TextLabel("Conecte os fones e clique em Cantar com afinação.",9,FontStyle.Regular,Muted);
            info.Dock = DockStyle.Bottom; info.Height = 23;
            health.Dock = DockStyle.Fill; health.TextAlign = ContentAlignment.MiddleLeft;
            footer.Controls.Add(health); footer.Controls.Add(status); footer.Controls.Add(info);
            root.Controls.Add(footer,0,3);
            SelectPage(0);
        }
        private static TableLayoutPanel Columns(float width, out FlowLayoutPanel left, out FlowLayoutPanel right)
        {
            var body = TwoColumns();
            body.Dock = DockStyle.Fill;
            body.ColumnStyles[0].Width = width; body.ColumnStyles[1].Width = 100 - width;
            left = Column(); right = Column();
            body.Controls.Add(left,0,0); body.Controls.Add(right,1,0);
            return body;
        }
        private void SelectPage(int page)
        {
            for (int i = 0; i < pages.Count; i++) {
                pages[i].Visible = i == page;
                navigation[i].Selected = i == page; navigation[i].Invalidate();
            }
            pages[page].BringToFront();
        }
        private Panel BuildPreset()
        {
            Panel p = CardPanel("Timbre vocal", "Escolha um ponto de partida para sua voz", 145);
            preset = Combo("Preset de voz");
            preset.Items.AddRange(new object[] { "Ao vivo", "Limpo", "Natural", "Pop", "Trap", "Ambiente" });
            preset.SelectedIndexChanged += delegate { if (!updating && preset.SelectedItem != null) ApplyPreset(preset.Text); };
            PlaceField(p,"PRESET",preset,65);
            return p;
        }
        private Panel BuildAppearance()
        {
            Panel p = CardPanel("Aparência", "A preferência fica salva neste computador", 230);
            var theme = Combo("Tema"); theme.Items.AddRange(new object[] {"Escuro","Claro"});
            var accent = Combo("Cor de destaque"); accent.Items.AddRange(new object[] {"Menta","Azul","Violeta","Âmbar"});
            theme.SelectedIndex = StudioTheme.Light ? 1 : 0; accent.SelectedIndex = StudioTheme.AccentIndex;
            PlaceField(p,"TEMA",theme,69); PlaceField(p,"COR DE DESTAQUE",accent,140);
            EventHandler change = delegate {
                StudioTheme.Light = theme.SelectedIndex == 1; StudioTheme.AccentIndex = accent.SelectedIndex;
                BackColor = Bg; ForeColor = Ink; ApplyColors(this);
                if (!StudioTheme.Save()) info.Text = "Não foi possível salvar a aparência no disco.";
                Invalidate(true);
            };
            theme.SelectedIndexChanged += change; accent.SelectedIndexChanged += change;
            return p;
        }
        private static void ApplyColors(Control parent)
        {
            foreach (Control c in parent.Controls) {
                if (c is StudioCard) c.BackColor = Card;
                else if (c is ComboBox) { c.BackColor = Inset; c.ForeColor = Ink; }
                else if (c is Label) c.ForeColor = (c.Tag as string) == "accent" ? Mint : (c.Tag as string) == "muted" ? Muted : Ink;
                ApplyColors(c);
            }
        }
    }
}
