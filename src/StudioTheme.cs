using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace Sonora
{
    // A small native control set keeps the executable portable and the visual language consistent.
    internal static class StudioTheme
    {
        internal static bool Light;
        internal static int AccentIndex;
        internal static Color Background { get { return Light ? Color.FromArgb(241, 244, 248) : Color.FromArgb(13, 16, 23); } }
        internal static Color Surface { get { return Light ? Color.White : Color.FromArgb(23, 28, 39); } }
        internal static Color Field { get { return Light ? Color.FromArgb(238, 242, 247) : Color.FromArgb(33, 41, 55); } }
        internal static Color Text { get { return Light ? Color.FromArgb(26, 35, 47) : Color.FromArgb(238, 242, 249); } }
        internal static Color Muted { get { return Light ? Color.FromArgb(83, 97, 115) : Color.FromArgb(162, 176, 195); } }
        internal static Color Border { get { return Light ? Color.FromArgb(213, 221, 232) : Color.FromArgb(48, 58, 75); } }
        internal static Color Accent { get { return AccentFor(AccentIndex); } }
        internal static Color PrimaryText { get { return Light ? Color.White : Color.FromArgb(12, 21, 28); } }
        internal static Color AccentFor(int i)
        {
            Color[] dark = { Color.FromArgb(85, 225, 182), Color.FromArgb(119, 180, 255), Color.FromArgb(191, 166, 255), Color.FromArgb(255, 202, 116) };
            Color[] light = { Color.FromArgb(0, 117, 94), Color.FromArgb(34, 93, 194), Color.FromArgb(111, 63, 182), Color.FromArgb(153, 91, 0) };
            return (Light ? light : dark)[Math.Max(0, Math.Min(3, i))];
        }
        internal static Color Blend(Color a, Color b, double amount)
        {
            return Color.FromArgb((int)(a.R * (1 - amount) + b.R * amount), (int)(a.G * (1 - amount) + b.G * amount), (int)(a.B * (1 - amount) + b.B * amount));
        }
        internal static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Min(Math.Min(r.Width, r.Height), radius * 2);
            if (d < 2) { path.AddRectangle(r); return path; }
            path.AddArc(r.Left, r.Top, d, d, 180, 90); path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90); path.CloseFigure(); return path;
        }
        private static string PreferencePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SONORA", "appearance.ini"); } }
        internal static void Load()
        {
            try { foreach (string line in File.ReadAllLines(PreferencePath)) { if (line == "theme=light") Light = true; if (line.StartsWith("accent=")) { int i; if (Int32.TryParse(line.Substring(7), out i)) AccentIndex = Math.Max(0, Math.Min(3, i)); } } } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        internal static bool Save()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)); File.WriteAllLines(PreferencePath, new[] { "theme=" + (Light ? "light" : "dark"), "accent=" + AccentIndex.ToString(CultureInfo.InvariantCulture) }); return true; }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
    }

    internal sealed class StudioCard : Panel
    {
        internal StudioCard() { DoubleBuffered = true; BackColor = StudioTheme.Surface; Padding = new Padding(20); Margin = new Padding(0, 0, 14, 14); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = ClientRectangle; r.Width--; r.Height--;
            using (GraphicsPath path = StudioTheme.Round(r, 13)) using (Pen p = new Pen(StudioTheme.Border)) e.Graphics.DrawPath(p, path);
        }
    }

    internal sealed class StudioButton : Button
    {
        internal bool Primary, Selected, Danger;
        internal int Swatch = -1;
        private bool hover;
        internal StudioButton(string text)
        {
            Text = text; AccessibleName = text; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            Height = 42; Width = 150; Cursor = Cursors.Hand; Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent.BackColor);
            Color background = Primary ? StudioTheme.Accent : Selected ? StudioTheme.Blend(StudioTheme.Surface, StudioTheme.Accent, .16) : StudioTheme.Field;
            Color foreground = Primary ? StudioTheme.PrimaryText : Selected ? StudioTheme.Accent : StudioTheme.Text;
            if (Danger) { background = StudioTheme.Light ? Color.FromArgb(255, 231, 234) : Color.FromArgb(73, 35, 47); foreground = StudioTheme.Light ? Color.FromArgb(158, 32, 59) : Color.FromArgb(255, 160, 176); }
            if (hover) background = StudioTheme.Blend(background, foreground, .08);
            if (!Enabled) { background = StudioTheme.Field; foreground = StudioTheme.Muted; }
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = StudioTheme.Round(r, 9))
            {
                using (SolidBrush b = new SolidBrush(background)) e.Graphics.FillPath(b, path);
                if (Focused || Selected) using (Pen p = new Pen(StudioTheme.Accent, Focused ? 2 : 1)) e.Graphics.DrawPath(p, path);
            }
            Rectangle textRect = r;
            if (Swatch >= 0)
            {
                using (SolidBrush b = new SolidBrush(StudioTheme.AccentFor(Swatch))) e.Graphics.FillEllipse(b, 14, Height / 2 - 7, 14, 14);
                textRect = new Rectangle(35, 0, Width - 42, Height);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, textRect, foreground, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class StudioSwitch : CheckBox
    {
        internal StudioSwitch(string text, bool initial)
        {
            Text = text; AccessibleName = text; Checked = initial; Height = 30; Width = 220; Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(StudioTheme.Surface);
            Rectangle track = new Rectangle(Width - 39, Height / 2 - 9, 36, 18);
            using (GraphicsPath p = StudioTheme.Round(track, 9)) using (SolidBrush b = new SolidBrush(Checked ? StudioTheme.Accent : StudioTheme.Border)) e.Graphics.FillPath(b, p);
            using (SolidBrush b = new SolidBrush(Checked ? StudioTheme.PrimaryText : StudioTheme.Muted)) e.Graphics.FillEllipse(b, Checked ? Width - 20 : Width - 36, Height / 2 - 6, 12, 12);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(0, 0, Math.Max(1, Width - 48), Height), Enabled ? StudioTheme.Text : StudioTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused) using (Pen p = new Pen(StudioTheme.Accent)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    internal sealed class StudioCombo : ComboBox
    {
        internal StudioCombo(string name)
        {
            AccessibleName = name; DropDownStyle = ComboBoxStyle.DropDownList; DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = 25;
            FlatStyle = FlatStyle.Flat; Height = 33; IntegralHeight = true; MaxDropDownItems = 12;
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool selected = (e.State & DrawItemState.Selected) != 0;
            Color bg = selected ? StudioTheme.Blend(StudioTheme.Field, StudioTheme.Accent, .16) : StudioTheme.Field;
            using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            string text = e.Index >= 0 && e.Index < Items.Count ? Items[e.Index].ToString() : Text;
            TextRenderer.DrawText(e.Graphics, text, Font, new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height), Enabled ? StudioTheme.Text : StudioTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
        }
        protected override void OnMouseWheel(MouseEventArgs e) { HandledMouseEventArgs h = e as HandledMouseEventArgs; if (h != null) h.Handled = true; }
    }

    internal sealed class StudioSlider : Control
    {
        internal readonly int Minimum, Maximum, DefaultValue;
        private readonly string caption, unit;
        private readonly double scale;
        private int value;
        internal event EventHandler ValueChanged;
        internal int Value
        {
            get { return value; }
            set { int next = Math.Max(Minimum, Math.Min(Maximum, value)); if (next == this.value) return; this.value = next; Invalidate(); AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
        }
        internal StudioSlider(string caption, int min, int max, int initial, string unit, double scale)
        {
            this.caption = caption; Minimum = min; Maximum = max; DefaultValue = initial; value = initial; this.unit = unit; this.scale = scale;
            AccessibleName = caption; AccessibleRole = AccessibleRole.Slider; TabStop = true; Height = 61; Width = 250;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
        }
        private string Formatted { get { return (value * scale).ToString(scale < 1 ? "0.0" : "0", CultureInfo.InvariantCulture) + unit; } }
        protected override AccessibleObject CreateAccessibilityInstance() { return new SliderAccessibility(this); }
        private sealed class SliderAccessibility : ControlAccessibleObject
        {
            private readonly StudioSlider owner;
            internal SliderAccessibility(StudioSlider owner) : base(owner) { this.owner = owner; }
            public override string Value { get { return owner.Formatted; } set { int parsed; if (Int32.TryParse(value, out parsed)) owner.Value = parsed; } }
            public override string DefaultAction { get { return "Ajustar com as setas"; } }
        }
        protected override bool IsInputKey(Keys keyData) { Keys key = keyData & Keys.KeyCode; return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End || base.IsInputKey(keyData); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int step = e.Shift ? Math.Max(1, (Maximum - Minimum) / 10) : 1;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) { Value -= step; e.Handled = true; }
            if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) { Value += step; e.Handled = true; }
            if (e.KeyCode == Keys.Home) { Value = Minimum; e.Handled = true; } if (e.KeyCode == Keys.End) { Value = Maximum; e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { Focus(); Capture = true; SetFromX(e.X); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Capture && e.Button == MouseButtons.Left) SetFromX(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { Capture = false; base.OnMouseUp(e); }
        protected override void OnDoubleClick(EventArgs e) { Value = DefaultValue; base.OnDoubleClick(e); }
        private void SetFromX(int x) { Value = Minimum + (int)Math.Round((Maximum - Minimum) * Math.Max(0, Math.Min(1, (x - 7.0) / Math.Max(1, Width - 14)))); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            TextRenderer.DrawText(e.Graphics, caption, Font, new Rectangle(0, 0, Math.Max(1, Width - 75), 24), StudioTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics, Formatted, Font, new Rectangle(Width - 75, 0, 75, 24), StudioTheme.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            float position = 7 + (Width - 14) * (float)(value - Minimum) / Math.Max(1, Maximum - Minimum);
            using (Pen p = new Pen(StudioTheme.Border, 4)) { p.StartCap = p.EndCap = LineCap.Round; e.Graphics.DrawLine(p, 7, 39, Width - 7, 39); }
            using (Pen p = new Pen(StudioTheme.Accent, 4)) { p.StartCap = p.EndCap = LineCap.Round; e.Graphics.DrawLine(p, 7, 39, position, 39); }
            using (SolidBrush b = new SolidBrush(StudioTheme.Accent)) e.Graphics.FillEllipse(b, position - 6, 33, 12, 12);
            if (Focused) using (Pen p = new Pen(StudioTheme.Accent)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    internal sealed class StudioLevelMeter : Control
    {
        private readonly string caption;
        private double level;
        private DateTime clipUntil;
        internal double Level { set { level = value; if (value >= .98) clipUntil = DateTime.UtcNow.AddSeconds(1); Invalidate(); } }
        internal StudioLevelMeter(string caption) { this.caption = caption; Height = 54; AccessibleName = "Nível de " + caption; DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(StudioTheme.Surface);
            double db = 20 * Math.Log10(Math.Max(.00001, level));
            bool clip = DateTime.UtcNow < clipUntil;
            TextRenderer.DrawText(e.Graphics, caption, Font, new Rectangle(0, 0, Width / 2, 21), StudioTheme.Muted, TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, clip ? "PICO" : level < .0001 ? "−∞ dB" : db.ToString("0.0") + " dB", Font, new Rectangle(Width / 2, 0, Width / 2, 21), clip ? Color.FromArgb(239, 99, 114) : StudioTheme.Text, TextFormatFlags.Right);
            int segments = Math.Max(8, Width / 9); double proportion = Math.Max(0, Math.Min(1, (db + 60) / 60));
            for (int i = 0; i < segments; i++)
            {
                Color c = i < segments * proportion ? i > segments * .9 ? Color.FromArgb(236, 116, 111) : i > segments * .75 ? Color.FromArgb(231, 182, 103) : StudioTheme.Accent : StudioTheme.Field;
                using (SolidBrush b = new SolidBrush(c)) e.Graphics.FillRectangle(b, i * Width / segments, 29, Math.Max(2, Width / segments - 3), 13);
            }
        }
    }

    internal sealed class StudioPitchMeter : Control
    {
        internal double Cents; internal bool HasPitch;
        internal StudioPitchMeter() { DoubleBuffered = true; Height = 43; AccessibleName = "Desvio de afinação em cents"; }
        protected override void OnPaint(PaintEventArgs e)
        {
            int center = Width / 2;
            using (Pen p = new Pen(StudioTheme.Border, 2)) e.Graphics.DrawLine(p, 3, 17, Width - 3, 17);
            using (SolidBrush b = new SolidBrush(StudioTheme.Blend(StudioTheme.Surface, StudioTheme.Accent, .16))) e.Graphics.FillRectangle(b, center - Width / 10, 9, Width / 5, 16);
            for (int i = 0; i <= 10; i++) using (Pen p = new Pen(i == 5 ? StudioTheme.Accent : StudioTheme.Muted)) e.Graphics.DrawLine(p, 4 + (Width - 8) * i / 10, i == 5 ? 4 : 12, 4 + (Width - 8) * i / 10, i == 5 ? 30 : 22);
            if (HasPitch) { float x = (float)(center + Math.Max(-50, Math.Min(50, Cents)) / 50 * (center - 6)); using (SolidBrush b = new SolidBrush(StudioTheme.Accent)) e.Graphics.FillEllipse(b, x - 5, 12, 10, 10); }
            using (Font f = new Font("Segoe UI", 7F)) { TextRenderer.DrawText(e.Graphics, "−50", f, new Point(0, 28), StudioTheme.Muted); TextRenderer.DrawText(e.Graphics, "+50 cents", f, new Rectangle(Width - 74, 28, 74, 15), StudioTheme.Muted, TextFormatFlags.Right); }
        }
    }
}


