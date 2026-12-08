using System.Drawing.Drawing2D;

namespace FanControl.UI;

/// <summary>Grafico de linhas dos ultimos minutos (temperaturas em °C e PWM em %, mesma escala 0..100).</summary>
public sealed class HistoryChart : Control
{
    private sealed class Series(string name, Color color)
    {
        public string Name = name;
        public Color Color = color;
        public readonly Queue<(DateTime t, double v)> Data = new();
    }

    private readonly Dictionary<string, Series> _series = [];
    private const int PadL = 36, PadR = 10, PadT = 24, PadB = 20;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(5);

    public HistoryChart()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        BackColor = Theme.Panel;
        Font = new Font("Segoe UI", 8.5f);
    }

    public void Add(string key, string name, Color color, DateTime t, double v)
    {
        if (!_series.TryGetValue(key, out var s)) _series[key] = s = new Series(name, color);
        s.Name = name;
        s.Color = color;
        s.Data.Enqueue((t, v));
        var limit = t - Window;
        while (s.Data.Count > 0 && s.Data.Peek().t < limit) s.Data.Dequeue();
    }

    public void Remove(string key) => _series.Remove(key);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var plot = new RectangleF(PadL, PadT, Math.Max(10, Width - PadL - PadR), Math.Max(10, Height - PadT - PadB));
        var now = DateTime.Now;

        using var grid = new Pen(Theme.Border) { DashStyle = DashStyle.Dot };
        using var dim = new SolidBrush(Theme.TextDim);
        for (int v = 0; v <= 100; v += 25)
        {
            float y = plot.Bottom - v / 100f * plot.Height;
            g.DrawLine(grid, plot.Left, y, plot.Right, y);
            g.DrawString(v.ToString(), Font, dim, 4, y - 7);
        }
        int mins = (int)Window.TotalMinutes;
        for (int m = 0; m <= mins; m++)
        {
            float x = plot.Right - (float)(m / Window.TotalMinutes) * plot.Width;
            g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
            if (m > 0) g.DrawString($"-{m}min", Font, dim, x - 16, plot.Bottom + 3);
        }

        float lx = PadL;
        foreach (var s in _series.Values)
        {
            var pts = new List<PointF>();
            void Flush()
            {
                if (pts.Count >= 2) { using var pen = new Pen(s.Color, 1.8f); g.DrawLines(pen, pts.ToArray()); }
                pts.Clear();
            }
            foreach (var (t, v) in s.Data)
            {
                if (double.IsNaN(v)) { Flush(); continue; }
                float x = plot.Right - (float)((now - t).TotalSeconds / Window.TotalSeconds) * plot.Width;
                float y = plot.Bottom - (float)(Math.Clamp(v, 0, 100) / 100.0) * plot.Height;
                pts.Add(new PointF(x, y));
            }
            Flush();

            // Legenda com o valor atual
            var lastV = s.Data.Count > 0 ? s.Data.Last().v : double.NaN;
            var label = double.IsNaN(lastV) ? s.Name : $"{s.Name} {lastV:0}";
            using var b = new SolidBrush(s.Color);
            g.FillRectangle(b, lx, 8, 10, 10);
            g.DrawString(label, Font, b, lx + 13, 5);
            lx += g.MeasureString(label, Font).Width + 26;
        }
    }
}
