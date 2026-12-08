using System.Drawing.Drawing2D;

namespace FanControl.UI;

public static class Theme
{
    public static readonly Color Back = Color.FromArgb(24, 26, 31);
    public static readonly Color Panel = Color.FromArgb(33, 36, 43);
    public static readonly Color PanelAlt = Color.FromArgb(42, 46, 55);
    public static readonly Color Border = Color.FromArgb(60, 65, 77);
    public static readonly Color Text = Color.FromArgb(228, 231, 236);
    public static readonly Color TextDim = Color.FromArgb(145, 152, 166);
    public static readonly Color Accent = Color.FromArgb(64, 156, 255);
    public static readonly Color Cpu = Color.FromArgb(255, 140, 66);
    public static readonly Color Gpu = Color.FromArgb(118, 214, 108);
    public static readonly Color Case = Color.FromArgb(92, 190, 255);
    public static readonly Color Fan = Color.FromArgb(200, 140, 255);
    public static readonly Color Ok = Color.FromArgb(80, 200, 120);
    public static readonly Color Warn = Color.FromArgb(255, 196, 64);
    public static readonly Color Bad = Color.FromArgb(240, 80, 80);

    public static Color TempColor(double t) =>
        double.IsNaN(t) ? TextDim : t < 55 ? Ok : t < 75 ? Warn : Bad;

    public static string FmtTemp(double t) => double.IsNaN(t) ? "--" : $"{t:0.0} °C";
    public static string FmtPct(double v) => double.IsNaN(v) ? "--" : $"{v:0} %";

    /// <summary>Icone de fan desenhado em codigo (sem arquivo .ico).</summary>
    public static Icon MakeFanIcon(Color color, int size = 32)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float c = size / 2f, r = size / 2f - 1;
            using var pen = new Pen(color, size / 12f);
            g.DrawEllipse(pen, 1, 1, size - 3, size - 3);
            using var brush = new SolidBrush(color);
            for (int i = 0; i < 4; i++)
            {
                using var path = new GraphicsPath();
                path.AddEllipse(c - r * 0.22f, c - r * 0.85f, r * 0.44f, r * 0.8f);
                using var m = new Matrix();
                m.RotateAt(i * 90 + 20, new PointF(c, c));
                path.Transform(m);
                g.FillPath(brush, path);
            }
            g.FillEllipse(brush, c - r * 0.18f, c - r * 0.18f, r * 0.36f, r * 0.36f);
        }
        var h = bmp.GetHicon();
        return (Icon)Icon.FromHandle(h).Clone();
    }
}
