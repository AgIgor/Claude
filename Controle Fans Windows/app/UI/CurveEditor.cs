using System.Drawing.Drawing2D;
using FanControl.Logic;

namespace FanControl.UI;

/// <summary>
/// Editor grafico da curva temperatura x PWM.
/// Arrastar move um ponto, duplo clique adiciona, botao direito remove.
/// </summary>
public sealed class CurveEditor : Control
{
    private const double TMin = 20, TMax = 100;
    private const int PadL = 44, PadR = 14, PadT = 14, PadB = 30;
    private const int HitRadius = 9;

    private List<CurvePoint>? _points;
    private int _drag = -1;
    private int _hover = -1;

    public object SyncRoot { get; set; } = new();
    public double CurrentTemp { get; set; } = double.NaN;
    public double CurrentDuty { get; set; } = double.NaN;
    public int MinDuty { get; set; }
    public Color LineColor { get; set; } = Theme.Accent;

    public event Action? CurveChanged;

    public CurveEditor()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        BackColor = Theme.Panel;
        Font = new Font("Segoe UI", 8.5f);
    }

    public List<CurvePoint>? Points
    {
        get => _points;
        set { _points = value; _drag = _hover = -1; Invalidate(); }
    }

    private RectangleF Plot => new(PadL, PadT, Math.Max(10, Width - PadL - PadR), Math.Max(10, Height - PadT - PadB));

    private PointF ToScreen(double t, double d)
    {
        var p = Plot;
        return new PointF(
            (float)(p.Left + (t - TMin) / (TMax - TMin) * p.Width),
            (float)(p.Bottom - d / 100.0 * p.Height));
    }

    private (double t, double d) FromScreen(Point s)
    {
        var p = Plot;
        double t = TMin + (s.X - p.Left) / p.Width * (TMax - TMin);
        double d = (p.Bottom - s.Y) / p.Height * 100.0;
        return (Math.Round(Math.Clamp(t, TMin, TMax)), Math.Round(Math.Clamp(d, 0, 100)));
    }

    private int HitTest(Point s)
    {
        if (_points == null) return -1;
        for (int i = 0; i < _points.Count; i++)
        {
            var p = ToScreen(_points[i].Temp, _points[i].Duty);
            if (Math.Abs(p.X - s.X) <= HitRadius && Math.Abs(p.Y - s.Y) <= HitRadius) return i;
        }
        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_points == null) return;
        int hit = HitTest(e.Location);
        if (e.Button == MouseButtons.Left && hit >= 0)
        {
            _drag = hit;
            Capture = true;
        }
        else if (e.Button == MouseButtons.Right && hit >= 0 && _points.Count > 2)
        {
            lock (SyncRoot) _points.RemoveAt(hit);
            _hover = -1;
            Changed();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_points == null) return;
        if (_drag >= 0)
        {
            var (t, d) = FromScreen(e.Location);
            // Mantem a ordem: nao deixa passar dos vizinhos
            if (_drag > 0) t = Math.Max(t, _points[_drag - 1].Temp + 1);
            if (_drag < _points.Count - 1) t = Math.Min(t, _points[_drag + 1].Temp - 1);
            lock (SyncRoot)
            {
                _points[_drag].Temp = t;
                _points[_drag].Duty = d;
            }
            Changed();
        }
        else
        {
            int h = HitTest(e.Location);
            if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Cross; Invalidate(); }
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = -1;
        Capture = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (_points == null || e.Button != MouseButtons.Left || HitTest(e.Location) >= 0) return;
        var (t, d) = FromScreen(e.Location);
        if (_points.Any(p => Math.Abs(p.Temp - t) < 1)) return;
        lock (SyncRoot)
        {
            _points.Add(new CurvePoint(t, d));
            _points.Sort((a, b) => a.Temp.CompareTo(b.Temp));
        }
        Changed();
    }

    private void Changed()
    {
        Invalidate();
        CurveChanged?.Invoke();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var plot = Plot;

        using var gridPen = new Pen(Theme.Border) { DashStyle = DashStyle.Dot };
        using var textBrush = new SolidBrush(Theme.TextDim);
        for (int d = 0; d <= 100; d += 20)
        {
            var y = ToScreen(TMin, d).Y;
            g.DrawLine(gridPen, plot.Left, y, plot.Right, y);
            g.DrawString($"{d}%", Font, textBrush, 4, y - 7);
        }
        for (int t = (int)TMin; t <= TMax; t += 10)
        {
            var x = ToScreen(t, 0).X;
            g.DrawLine(gridPen, x, plot.Top, x, plot.Bottom);
            g.DrawString($"{t}°", Font, textBrush, x - 9, plot.Bottom + 6);
        }

        // Faixa abaixo do duty minimo
        if (MinDuty > 0)
        {
            var yMin = ToScreen(TMin, MinDuty).Y;
            using var b = new SolidBrush(Color.FromArgb(28, Theme.Bad));
            g.FillRectangle(b, plot.Left, yMin, plot.Width, plot.Bottom - yMin);
        }

        if (_points == null || _points.Count == 0) return;
        List<CurvePoint> pts;
        lock (SyncRoot) pts = _points.OrderBy(p => p.Temp).Select(p => new CurvePoint(p.Temp, p.Duty)).ToList();

        var line = new List<PointF> { ToScreen(TMin, pts[0].Duty) };
        line.AddRange(pts.Select(p => ToScreen(p.Temp, p.Duty)));
        line.Add(ToScreen(TMax, pts[^1].Duty));

        using (var fill = new GraphicsPath())
        {
            fill.AddLines(line.ToArray());
            fill.AddLine(line[^1], new PointF(plot.Right, plot.Bottom));
            fill.AddLine(new PointF(plot.Right, plot.Bottom), new PointF(plot.Left, plot.Bottom));
            fill.CloseFigure();
            using var fb = new LinearGradientBrush(plot, Color.FromArgb(70, LineColor), Color.FromArgb(5, LineColor), 90f);
            g.FillPath(fb, fill);
        }
        using (var pen = new Pen(LineColor, 2.2f))
            g.DrawLines(pen, line.ToArray());

        for (int i = 0; i < pts.Count; i++)
        {
            var p = ToScreen(pts[i].Temp, pts[i].Duty);
            bool hot = i == _hover || i == _drag;
            float r = hot ? 7 : 5;
            using var pb = new SolidBrush(hot ? Color.White : LineColor);
            g.FillEllipse(pb, p.X - r, p.Y - r, 2 * r, 2 * r);
            if (hot)
            {
                using var tb = new SolidBrush(Theme.Text);
                g.DrawString($"{pts[i].Temp:0}°C → {pts[i].Duty:0}%", Font, tb, Math.Min(p.X + 8, plot.Right - 90), Math.Max(p.Y - 22, plot.Top));
            }
        }

        // Ponto de operacao atual
        if (!double.IsNaN(CurrentTemp) && !double.IsNaN(CurrentDuty))
        {
            var p = ToScreen(Math.Clamp(CurrentTemp, TMin, TMax), CurrentDuty);
            using var cp = new Pen(Color.FromArgb(160, Theme.Warn)) { DashStyle = DashStyle.Dash };
            g.DrawLine(cp, p.X, plot.Top, p.X, plot.Bottom);
            g.DrawLine(cp, plot.Left, p.Y, plot.Right, p.Y);
            using var cb = new SolidBrush(Theme.Warn);
            g.FillEllipse(cb, p.X - 5, p.Y - 5, 10, 10);
            g.DrawString($"{CurrentTemp:0.0}°C  {CurrentDuty:0}%", Font, cb, plot.Left + 4, plot.Top + 2);
        }

        using var hb = new SolidBrush(Theme.TextDim);
        var hint = "arraste: mover · duplo clique: adicionar · botão direito: remover";
        var sz = g.MeasureString(hint, Font);
        g.DrawString(hint, Font, hb, plot.Right - sz.Width, plot.Top + 2);
    }
}
