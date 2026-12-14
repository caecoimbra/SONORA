using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Sonora
{
    // Five seconds of input pitch relative to the selected scale.
    internal sealed class IntonationHistory : Control
    {
        private const int Capacity = 128;
        private readonly double[] cents = new double[Capacity];
        private readonly long[] times = new long[Capacity];
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private int head, length;
        internal IntonationHistory() { DoubleBuffered = true; AccessibleName = "Histórico do desvio de afinação da entrada nos últimos cinco segundos"; }
        internal void Push(double value)
        {
            cents[head] = value;
            times[head] = clock.ElapsedMilliseconds;
            head = (head + 1) % Capacity;
            length = Math.Min(Capacity, length + 1);
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(StudioTheme.Field);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int left = 34, right = Width - 10, middle = Height / 2;
            using (var grid = new Pen(StudioTheme.Border))
            using (var center = new Pen(StudioTheme.Muted))
            using (var line = new Pen(StudioTheme.Accent, 2.5f))
            {
                for (int j = 0; j <= 5; j++)
                {
                    int x = left + j * (right - left) / 5;
                    g.DrawLine(grid,x,6,x,Height-6);
                }
                g.DrawLine(center,left,middle,right,middle);
                TextRenderer.DrawText(g,"+50",Font,new Point(1,0),StudioTheme.Muted);
                TextRenderer.DrawText(g,"0",Font,new Point(9,middle-9),StudioTheme.Muted);
                TextRenderer.DrawText(g,"−50",Font,new Point(1,Height-20),StudioTheme.Muted);
                long now = clock.ElapsedMilliseconds;
                PointF previous = PointF.Empty;
                for (int i = 0; i < length; i++)
                {
                    int at = (head - length + i + Capacity) % Capacity;
                    double age = (now-times[at])/5000.0;
                    if (age > 1 || Double.IsNaN(cents[at])) { previous = PointF.Empty; continue; }
                    float x = (float)(right - age * (right-left));
                    float y = (float)(middle - Math.Max(-50,Math.Min(50,cents[at])) / 50 * (middle-6));
                    var point = new PointF(x,y);
                    if (!previous.IsEmpty) g.DrawLine(line,previous,point);
                    previous = point;
                }
            }
        }
    }
}
