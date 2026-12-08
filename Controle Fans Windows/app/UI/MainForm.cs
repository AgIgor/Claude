using System.Diagnostics;
using FanControl.Logic;
using FanControl.Sensors;

namespace FanControl.UI;

public sealed class MainForm : Form
{
    private readonly AppConfig _cfg;
    private readonly ControlEngine _engine;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 800 };
    private bool _allowShow;
    private bool _reallyExit;
    private bool _loading;
    private int _selected;
    private string _sourcesKey = "";
    private readonly List<string> _log = [];

    // Topo
    private readonly Label _lblConn = new();
    private readonly Label _lblLog = new();
    private readonly Button _btnAdmin = new();
    private readonly ToolTip _tip = new();

    // Esquerda
    private readonly Tile _tileCpu = new("CPU", Theme.Cpu);
    private readonly Tile _tileGpu = new("GPU", Theme.Gpu);
    private readonly Tile _tileCase = new("GABINETE", Theme.Case);
    private readonly NumericUpDown _nudCritCpu = Nud(60, 110, 1, 0);
    private readonly NumericUpDown _nudCritCase = Nud(35, 80, 1, 0);
    private readonly CheckBox _chkAutoStart = Chk("Iniciar com o Windows");
    private readonly CheckBox _chkStartMin = Chk("Iniciar minimizado");
    private readonly CheckBox _chkToTray = Chk("Fechar/minimizar para a bandeja");

    // Fans
    private readonly DataGridView _grid = new();
    private readonly TextBox _txtName = new();
    private readonly ComboBox _cmbMode = Combo();
    private readonly ComboBox _cmbSource = Combo();
    private readonly NumericUpDown _nudFixed = Nud(0, 100, 5, 0);
    private readonly NumericUpDown _nudMin = Nud(0, 100, 1, 0);
    private readonly CheckBox _chkStop = Chk("Parar abaixo do mínimo");
    private readonly NumericUpDown _nudHyst = Nud(0, 15, 0.5m, 1);
    private readonly NumericUpDown _nudUp = Nud(1, 100, 1, 0);
    private readonly NumericUpDown _nudDown = Nud(1, 100, 1, 0);
    private readonly CurveEditor _curve = new() { Dock = DockStyle.Fill };
    private readonly HistoryChart _chart = new() { Dock = DockStyle.Fill };

    private static readonly Color[] FanColors =
    [
        Theme.Fan, Color.FromArgb(255, 105, 180), Color.FromArgb(255, 230, 90), Color.FromArgb(90, 230, 210),
        Color.FromArgb(180, 180, 255), Color.FromArgb(255, 170, 120),
    ];

    public MainForm(AppConfig cfg, bool startMinimized)
    {
        _cfg = cfg;
        _allowShow = !startMinimized;
        _engine = new ControlEngine(cfg);
        _curve.SyncRoot = _engine.ConfigLock;

        Text = "Controle de Fans USB";
        Icon = Theme.MakeFanIcon(Theme.Accent);
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        MinimumSize = new Size(1080, 800);
        Size = new Size(1300, 900);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();

        _tray = new NotifyIcon { Icon = Theme.MakeFanIcon(Color.White), Text = "Controle de Fans USB", Visible = true };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, (_, _) => ShowFromTray());
        menu.Items.Add("Abrir pasta de configuração", null, (_, _) =>
        {
            Directory.CreateDirectory(AppConfig.Folder);
            Process.Start("explorer.exe", AppConfig.Folder);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowFromTray();

        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveConfig(); };

        LoadGlobalSettings();
        LoadEditor(0);
        ActiveControl = _grid;

        _ = Handle;  // cria o handle mesmo oculto, para receber BeginInvoke
        _engine.Updated += s => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => UpdateUi(s)); };
        _engine.Device.ConnectionChanged += () => { if (IsHandleCreated && !IsDisposed) BeginInvoke(ScheduleSave); };
        _engine.Device.Log += msg => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => AddLog(msg)); };
        _engine.Start();
    }

    // =======================================================================
    // Layout
    // =======================================================================
    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(10) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));
        Controls.Add(root);

        // --- topo
        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0, 0, 0, 6) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _lblConn.AutoSize = true;
        _lblConn.Font = new Font("Segoe UI Semibold", 11f);
        _lblConn.Anchor = AnchorStyles.Left;
        _lblConn.Text = "● Procurando placa…";
        _lblConn.ForeColor = Theme.Warn;
        _lblLog.AutoSize = false;
        _lblLog.Dock = DockStyle.Fill;
        _lblLog.TextAlign = ContentAlignment.MiddleRight;
        _lblLog.ForeColor = Theme.TextDim;
        _lblLog.AutoEllipsis = true;
        StyleButton(_btnAdmin, "Reiniciar como administrador");
        _btnAdmin.Anchor = AnchorStyles.Right;
        _btnAdmin.AutoSize = true;
        _btnAdmin.Visible = !Program.IsAdmin();
        _btnAdmin.Click += (_, _) =>
        {
            if (Program.RestartAsAdmin()) ExitApp();
        };
        _tip.SetToolTip(_btnAdmin, "A temperatura da CPU só pode ser lida com privilégio de administrador.");
        top.Controls.Add(_lblConn, 0, 0);
        top.Controls.Add(_lblLog, 1, 0);
        top.Controls.Add(_btnAdmin, 2, 0);
        root.Controls.Add(top, 0, 0);
        root.SetColumnSpan(top, 2);

        // --- coluna esquerda
        var left = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, Margin = new Padding(0, 0, 10, 0),
        };
        left.Controls.Add(_tileCpu);
        left.Controls.Add(_tileGpu);
        left.Controls.Add(_tileCase);
        left.Controls.Add(BuildSettings());
        root.Controls.Add(left, 0, 1);
        root.SetRowSpan(left, 2);

        // --- fans + editor
        var center = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = new Padding(0) };
        center.RowStyles.Add(new RowStyle(SizeType.Absolute, 140));
        center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        BuildGrid();
        center.Controls.Add(_grid, 0, 0);
        center.Controls.Add(BuildEditor(), 0, 1);
        root.Controls.Add(center, 1, 1);

        _chart.Margin = new Padding(0, 8, 0, 0);
        root.Controls.Add(_chart, 1, 2);
    }

    private Control BuildSettings()
    {
        var box = new TableLayoutPanel
        {
            Width = 250, AutoSize = true, ColumnCount = 2, BackColor = Theme.Panel,
            Padding = new Padding(10), Margin = new Padding(0, 4, 0, 0),
        };
        box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        box.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
        var title = new Label { Text = "PROTEÇÃO E SISTEMA", ForeColor = Theme.TextDim, AutoSize = true, Font = new Font("Segoe UI Semibold", 8.5f), Margin = new Padding(0, 0, 0, 6) };
        box.Controls.Add(title, 0, 0);
        box.SetColumnSpan(title, 2);
        AddRow(box, "100% se CPU/GPU ≥ (°C)", _nudCritCpu);
        AddRow(box, "100% se gabinete ≥ (°C)", _nudCritCase);
        foreach (var c in new[] { _chkAutoStart, _chkStartMin, _chkToTray })
        {
            box.Controls.Add(c);
            box.SetColumnSpan(c, 2);
        }
        var btnScan = new Button();
        StyleButton(btnScan, "Reprocurar sensores do gabinete");
        btnScan.AutoSize = true;
        btnScan.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        btnScan.Margin = new Padding(0, 8, 0, 0);
        btnScan.Click += (_, _) => _engine.Device.RescanSensors();
        box.Controls.Add(btnScan);
        box.SetColumnSpan(btnScan, 2);

        _nudCritCpu.ValueChanged += (_, _) => { if (_loading) return; lock (_engine.ConfigLock) _cfg.CriticalCpuGpu = (double)_nudCritCpu.Value; ScheduleSave(); };
        _nudCritCase.ValueChanged += (_, _) => { if (_loading) return; lock (_engine.ConfigLock) _cfg.CriticalCase = (double)_nudCritCase.Value; ScheduleSave(); };
        _chkStartMin.CheckedChanged += (_, _) => { if (_loading) return; _cfg.StartMinimized = _chkStartMin.Checked; ScheduleSave(); };
        _chkToTray.CheckedChanged += (_, _) => { if (_loading) return; _cfg.MinimizeToTray = _chkToTray.Checked; ScheduleSave(); };
        _chkAutoStart.CheckedChanged += (_, _) =>
        {
            if (_loading) return;
            if (!AutoStart.Set(_chkAutoStart.Checked, out var err))
            {
                MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _loading = true;
                _chkAutoStart.Checked = !_chkAutoStart.Checked;
                _loading = false;
            }
        };
        return box;
    }

    private void BuildGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = Theme.Panel;
        _grid.BorderStyle = BorderStyle.None;
        _grid.GridColor = Theme.Border;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        _grid.ColumnHeadersHeight = 30;
        _grid.RowTemplate.Height = 28;
        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.PanelAlt, ForeColor = Theme.TextDim, SelectionBackColor = Theme.PanelAlt,
            Font = new Font("Segoe UI Semibold", 9f),
        };
        _grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Panel, ForeColor = Theme.Text,
            SelectionBackColor = Color.FromArgb(45, 70, 110), SelectionForeColor = Color.White,
        };
        _grid.Columns.Add("fan", "Fan");
        _grid.Columns.Add("rpm", "RPM");
        _grid.Columns.Add("pwm", "PWM");
        _grid.Columns.Add("mode", "Modo");
        _grid.Columns.Add("src", "Fonte");
        _grid.Columns.Add("temp", "Temp. fonte");
        _grid.Columns["fan"]!.FillWeight = 120;
        _grid.Columns["src"]!.FillWeight = 160;
        foreach (DataGridViewColumn c in _grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
        _grid.SelectionChanged += (_, _) =>
        {
            if (_grid.CurrentRow == null || _loading) return;
            if (_grid.CurrentRow.Index != _selected) LoadEditor(_grid.CurrentRow.Index);
        };
    }

    private Control BuildEditor()
    {
        var wrap = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 8, 0, 0) };
        wrap.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340));
        wrap.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Theme.Panel,
            Padding = new Padding(10), Margin = new Padding(0, 0, 8, 0), AutoScroll = true,
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _txtName.BackColor = Theme.PanelAlt;
        _txtName.ForeColor = Theme.Text;
        _txtName.BorderStyle = BorderStyle.FixedSingle;
        _cmbMode.Items.AddRange(["Curva", "Fixo"]);

        AddRow(form, "Nome", _txtName);
        AddRow(form, "Modo", _cmbMode);
        AddRow(form, "Fonte de temp.", _cmbSource);
        AddRow(form, "PWM fixo (%)", _nudFixed);
        AddRow(form, "PWM mínimo (%)", _nudMin);
        form.Controls.Add(_chkStop);
        form.SetColumnSpan(_chkStop, 2);
        AddRow(form, "Histerese (°C)", _nudHyst);
        AddRow(form, "Subida (%/s)", _nudUp);
        AddRow(form, "Descida (%/s)", _nudDown);

        var presets = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        foreach (var (name, pts) in Presets)
        {
            var b = new Button();
            StyleButton(b, name);
            b.AutoSize = true;
            b.Click += (_, _) => ApplyPreset(pts);
            presets.Controls.Add(b);
        }
        var copy = new Button();
        StyleButton(copy, "Copiar curva para todas");
        copy.AutoSize = true;
        copy.Click += (_, _) => CopyCurveToAll();
        presets.Controls.Add(copy);
        form.Controls.Add(presets);
        form.SetColumnSpan(presets, 2);

        _txtName.TextChanged += (_, _) => ApplyEditor();
        _cmbMode.SelectedIndexChanged += (_, _) => ApplyEditor();
        _cmbSource.SelectedIndexChanged += (_, _) => ApplyEditor();
        foreach (var n in new[] { _nudFixed, _nudMin, _nudHyst, _nudUp, _nudDown }) n.ValueChanged += (_, _) => ApplyEditor();
        _chkStop.CheckedChanged += (_, _) => ApplyEditor();
        _curve.CurveChanged += ScheduleSave;

        wrap.Controls.Add(form, 0, 0);
        wrap.Controls.Add(_curve, 1, 0);
        return wrap;
    }

    private static readonly (string, CurvePoint[])[] Presets =
    [
        ("Silencioso", [new(30, 20), new(50, 30), new(65, 45), new(75, 70), new(85, 100)]),
        ("Equilibrado", [.. FanConfig.DefaultCurve()]),
        ("Desempenho", [new(30, 40), new(45, 55), new(60, 75), new(70, 90), new(78, 100)]),
    ];

    // =======================================================================
    // Editor da fan selecionada
    // =======================================================================
    private FanConfig? SelectedFan => _selected < _cfg.Fans.Count ? _cfg.Fans[_selected] : null;

    private void LoadEditor(int index)
    {
        _selected = index;
        var f = SelectedFan;
        _loading = true;
        try
        {
            foreach (Control c in new Control[] { _txtName, _cmbMode, _cmbSource, _nudFixed, _nudMin, _chkStop, _nudHyst, _nudUp, _nudDown, _curve })
                c.Enabled = f != null;
            if (f == null) { _curve.Points = null; return; }
            _txtName.Text = f.Name;
            _cmbMode.SelectedIndex = f.Mode == FanMode.Curve ? 0 : 1;
            SelectSource(f.Source);
            _nudFixed.Value = Math.Clamp(f.FixedDuty, 0, 100);
            _nudMin.Value = Math.Clamp(f.MinDuty, 0, 100);
            _chkStop.Checked = f.StopBelowMin;
            _nudHyst.Value = (decimal)Math.Clamp(f.Hysteresis, 0, 15);
            _nudUp.Value = (decimal)Math.Clamp(f.RampUp, 1, 100);
            _nudDown.Value = (decimal)Math.Clamp(f.RampDown, 1, 100);
            _curve.Points = f.Curve;
            _curve.MinDuty = f.MinDuty;
            _curve.LineColor = FanColors[index % FanColors.Length];
            UpdateModeEnables(f);
        }
        finally { _loading = false; }
    }

    private void ApplyEditor()
    {
        if (_loading) return;
        var f = SelectedFan;
        if (f == null) return;
        lock (_engine.ConfigLock)
        {
            f.Name = _txtName.Text.Trim().Length > 0 ? _txtName.Text.Trim() : $"Fan {_selected + 1}";
            f.Mode = _cmbMode.SelectedIndex == 1 ? FanMode.Fixed : FanMode.Curve;
            if (_cmbSource.SelectedItem is SourceItem si) f.Source = si.Id;
            f.FixedDuty = (int)_nudFixed.Value;
            f.MinDuty = (int)_nudMin.Value;
            f.StopBelowMin = _chkStop.Checked;
            f.Hysteresis = (double)_nudHyst.Value;
            f.RampUp = (double)_nudUp.Value;
            f.RampDown = (double)_nudDown.Value;
        }
        _curve.MinDuty = f.MinDuty;
        UpdateModeEnables(f);
        ScheduleSave();
    }

    private void UpdateModeEnables(FanConfig f)
    {
        bool curve = f.Mode == FanMode.Curve;
        _nudFixed.Enabled = !curve;
        foreach (Control c in new Control[] { _cmbSource, _nudMin, _chkStop, _nudHyst, _nudUp, _nudDown, _curve }) c.Enabled = curve;
        _curve.Invalidate();
    }

    private void ApplyPreset(CurvePoint[] pts)
    {
        var f = SelectedFan;
        if (f == null) return;
        lock (_engine.ConfigLock)
        {
            f.Curve.Clear();
            f.Curve.AddRange(pts.Select(p => new CurvePoint(p.Temp, p.Duty)));
        }
        _curve.Invalidate();
        ScheduleSave();
    }

    private void CopyCurveToAll()
    {
        var f = SelectedFan;
        if (f == null) return;
        lock (_engine.ConfigLock)
        {
            foreach (var other in _cfg.Fans.Where(o => o != f))
            {
                other.Curve = f.Curve.Select(p => new CurvePoint(p.Temp, p.Duty)).ToList();
                other.MinDuty = f.MinDuty;
                other.StopBelowMin = f.StopBelowMin;
                other.Hysteresis = f.Hysteresis;
                other.RampUp = f.RampUp;
                other.RampDown = f.RampDown;
            }
        }
        ScheduleSave();
    }

    // =======================================================================
    // Fontes de temperatura
    // =======================================================================
    private sealed record SourceItem(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private List<SourceItem> BuildSources(Snapshot? s)
    {
        var list = new List<SourceItem>
        {
            new("cpugpu", "Maior entre CPU e GPU"),
            new("cpu", "CPU"),
            new("gpu", "GPU"),
            new("case:max", "Gabinete (maior sensor)"),
            new("all", "Maior de todos"),
        };
        int caseCount = s?.CaseTemps.Length ?? 0;
        for (int i = 0; i < caseCount; i++) list.Add(new($"case:{i}", $"Gabinete sensor {i + 1}"));
        if (s != null)
            list.AddRange(s.AllTemps.OrderBy(t => t.Label).Select(t => new SourceItem("lhm:" + t.Id, t.Label)));
        return list;
    }

    private void RefreshSources(Snapshot? s)
    {
        var items = BuildSources(s);
        var key = string.Join('|', items.Select(i => i.Id));
        var f = SelectedFan;
        // Garante que a fonte salva aparece mesmo se o sensor sumiu
        if (f != null && items.All(i => i.Id != f.Source)) items.Add(new SourceItem(f.Source, f.Source + " (indisponível)"));
        key += "|" + f?.Source;
        if (key == _sourcesKey || _cmbSource.DroppedDown) return;
        _sourcesKey = key;

        bool was = _loading;
        _loading = true;
        _cmbSource.BeginUpdate();
        _cmbSource.Items.Clear();
        foreach (var i in items) _cmbSource.Items.Add(i);
        _cmbSource.EndUpdate();
        if (f != null) SelectSource(f.Source);
        _loading = was;
    }

    private void SelectSource(string id)
    {
        if (_cmbSource.Items.Count == 0) RefreshSources(_engine.Last);
        for (int i = 0; i < _cmbSource.Items.Count; i++)
            if (_cmbSource.Items[i] is SourceItem si && si.Id == id) { _cmbSource.SelectedIndex = i; return; }
        _sourcesKey = "";  // forca reconstruir incluindo esta fonte
        RefreshSources(_engine.Last);
    }

    private string SourceLabel(string id)
    {
        foreach (var o in _cmbSource.Items)
            if (o is SourceItem si && si.Id == id) return si.Label.Replace(" (indisponível)", "");
        return id;
    }

    // =======================================================================
    // Atualizacao periodica
    // =======================================================================
    private void UpdateUi(Snapshot s)
    {
        // Conexao
        if (s.Critical)
        {
            _lblConn.Text = "▲ TEMPERATURA CRÍTICA — todas as fans a 100%";
            _lblConn.ForeColor = Theme.Bad;
        }
        else if (s.Connected)
        {
            var d = _engine.Device;
            _lblConn.Text = $"● {d.PortName} · {d.Board} · {d.FanCount} fans · " + (s.DeviceHostMode ? "controle pelo PC" : "aguardando…");
            _lblConn.ForeColor = Theme.Ok;
        }
        else
        {
            _lblConn.Text = "● Procurando placa na USB…";
            _lblConn.ForeColor = Theme.Warn;
        }

        // Cartoes
        bool admin = Program.IsAdmin();
        _tileCpu.Title = Short(_engine.Sensors.CpuName, "CPU");
        _tileCpu.SetValue(s.CpuTemp, $"Uso {Theme.FmtPct(s.CpuLoad)}" + (double.IsNaN(s.CpuTemp) && !admin ? "  ·  requer admin" : ""));
        _tileGpu.Title = Short(_engine.Sensors.GpuName, "GPU");
        _tileGpu.SetValue(s.GpuTemp, $"Uso {Theme.FmtPct(s.GpuLoad)}");
        double caseMax = s.CaseTemps.Where(t => !double.IsNaN(t)).DefaultIfEmpty(double.NaN).Max();
        _tileCase.SetValue(caseMax, s.CaseTemps.Length == 0
            ? (s.Connected ? "nenhum DS18B20 encontrado" : "placa desconectada")
            : string.Join("  ", s.CaseTemps.Select((t, i) => $"S{i + 1}: {(double.IsNaN(t) ? "--" : t.ToString("0.0"))}")));

        // Tabela de fans
        RefreshSources(s);
        int n = _cfg.Fans.Count;
        if (_grid.Rows.Count != n)
        {
            _loading = true;
            _grid.Rows.Clear();
            for (int i = 0; i < n; i++) _grid.Rows.Add();
            if (n > 0) _grid.CurrentCell = _grid.Rows[Math.Min(_selected, n - 1)].Cells[0];
            _loading = false;
            LoadEditor(Math.Min(_selected, Math.Max(0, n - 1)));
        }
        for (int i = 0; i < n; i++)
        {
            var f = _cfg.Fans[i];
            var cells = _grid.Rows[i].Cells;
            bool active = s.Connected && i < _engine.Device.FanCount;
            cells[0].Value = f.Name;
            cells[0].Style.ForeColor = FanColors[i % FanColors.Length];
            cells[1].Value = active && i < s.Rpm.Length ? s.Rpm[i].ToString() : "--";
            cells[2].Value = i < s.Duty.Length ? $"{s.Duty[i]} %" : "--";
            cells[3].Value = f.Mode == FanMode.Curve ? "Curva" : "Fixo";
            cells[4].Value = f.Mode == FanMode.Curve ? SourceLabel(f.Source) : "—";
            double st = i < s.SourceTemps.Length ? s.SourceTemps[i] : double.NaN;
            cells[5].Value = f.Mode == FanMode.Curve ? Theme.FmtTemp(st) : "—";
            cells[5].Style.ForeColor = Theme.TempColor(st);
        }

        // Ponto atual na curva
        if (_selected < s.Duty.Length)
        {
            _curve.CurrentTemp = _selected < s.SourceTemps.Length ? s.SourceTemps[_selected] : double.NaN;
            _curve.CurrentDuty = s.Duty[_selected];
            _curve.Invalidate();
        }

        // Grafico
        _chart.Add("cpu", "CPU °C", Theme.Cpu, s.Time, s.CpuTemp);
        _chart.Add("gpu", "GPU °C", Theme.Gpu, s.Time, s.GpuTemp);
        _chart.Add("case", "Gabinete °C", Theme.Case, s.Time, caseMax);
        _chart.Add("cpuload", "CPU uso %", Color.FromArgb(150, Theme.Cpu), s.Time, s.CpuLoad);
        _chart.Add("gpuload", "GPU uso %", Color.FromArgb(150, Theme.Gpu), s.Time, s.GpuLoad);
        for (int i = 0; i < s.Duty.Length && i < n; i++)
            _chart.Add($"fan{i}", $"{_cfg.Fans[i].Name} %", FanColors[i % FanColors.Length], s.Time, s.Duty[i]);
        if (Visible) _chart.Invalidate();

        // Bandeja (limite de 127 caracteres)
        var tray = $"CPU {Theme.FmtTemp(s.CpuTemp)} · GPU {Theme.FmtTemp(s.GpuTemp)} · Gab {Theme.FmtTemp(caseMax)}";
        _tray.Text = tray.Length > 127 ? tray[..127] : tray;
    }

    private static string Short(string name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        return name.Length > 30 ? name[..30] + "…" : name;
    }

    private void AddLog(string msg)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {msg}";
        _log.Add(line);
        if (_log.Count > 30) _log.RemoveAt(0);
        _lblLog.Text = line;
        _tip.SetToolTip(_lblLog, string.Join(Environment.NewLine, _log));
    }

    // =======================================================================
    // Configuracao
    // =======================================================================
    private void LoadGlobalSettings()
    {
        _loading = true;
        _nudCritCpu.Value = (decimal)Math.Clamp(_cfg.CriticalCpuGpu, 60, 110);
        _nudCritCase.Value = (decimal)Math.Clamp(_cfg.CriticalCase, 35, 80);
        _chkStartMin.Checked = _cfg.StartMinimized;
        _chkToTray.Checked = _cfg.MinimizeToTray;
        _chkAutoStart.Checked = AutoStart.IsEnabled();
        _loading = false;
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveConfig()
    {
        try { lock (_engine.ConfigLock) _cfg.Save(); }
        catch (Exception ex) { AddLog("Erro ao salvar configuração: " + ex.Message); }
    }

    // =======================================================================
    // Janela / bandeja
    // =======================================================================
    protected override void SetVisibleCore(bool value) => base.SetVisibleCore(_allowShow && value);

    private void ShowFromTray()
    {
        _allowShow = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && _cfg.MinimizeToTray) Hide();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_reallyExit && e.CloseReason == CloseReason.UserClosing && _cfg.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _saveTimer.Stop();
        SaveConfig();
        _engine.Dispose();   // devolve a placa ao modo de seguranca
        _tray.Visible = false;
        _tray.Dispose();
        base.OnFormClosed(e);
    }

    private void ExitApp()
    {
        _reallyExit = true;
        Close();
    }

    // =======================================================================
    // Helpers de controles
    // =======================================================================
    private static NumericUpDown Nud(decimal min, decimal max, decimal inc, int decimals) => new NoWheelNumeric
    {
        Minimum = min, Maximum = max, Increment = inc, DecimalPlaces = decimals,
        BackColor = Theme.PanelAlt, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
        Dock = DockStyle.Fill, Margin = new Padding(3, 2, 3, 2),
    };

    private static CheckBox Chk(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 6, 0, 2),
    };

    private static ComboBox Combo() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
        BackColor = Theme.PanelAlt, ForeColor = Theme.Text, Dock = DockStyle.Fill,
    };

    private static void StyleButton(Button b, string text)
    {
        b.Text = text;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Theme.Border;
        b.BackColor = Theme.PanelAlt;
        b.ForeColor = Theme.Text;
        b.Padding = new Padding(6, 2, 6, 2);
        b.Cursor = Cursors.Hand;
    }

    private static void AddRow(TableLayoutPanel t, string label, Control c)
    {
        t.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Theme.TextDim, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 4, 0) });
        c.Dock = DockStyle.Fill;
        t.Controls.Add(c);
    }
}

/// <summary>Cartao com temperatura grande e uma linha de detalhe.</summary>
internal sealed class Tile : Panel
{
    private readonly Label _title = new();
    private readonly Label _value = new();
    private readonly Label _sub = new();
    private readonly Color _accent;

    public Tile(string title, Color accent)
    {
        _accent = accent;
        Width = 250;
        Height = 104;
        BackColor = Theme.Panel;
        Margin = new Padding(0, 0, 0, 10);
        Padding = new Padding(14, 8, 10, 8);

        _title.Text = title;
        _title.Dock = DockStyle.Top;
        _title.Height = 20;
        _title.ForeColor = Theme.TextDim;
        _title.Font = new Font("Segoe UI Semibold", 8.5f);
        _title.AutoEllipsis = true;

        _value.Text = "--";
        _value.Dock = DockStyle.Top;
        _value.Height = 44;
        _value.Font = new Font("Segoe UI Semibold", 24f);
        _value.ForeColor = Theme.TextDim;

        _sub.Dock = DockStyle.Fill;
        _sub.ForeColor = Theme.TextDim;
        _sub.AutoEllipsis = true;

        Controls.Add(_sub);
        Controls.Add(_value);
        Controls.Add(_title);
    }

    public string Title
    {
        get => _title.Text;
        set { if (_title.Text != value) _title.Text = value.ToUpperInvariant(); }
    }

    public void SetValue(double temp, string sub)
    {
        _value.Text = Theme.FmtTemp(temp);
        _value.ForeColor = Theme.TempColor(temp);
        _sub.Text = sub;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var b = new SolidBrush(_accent);
        e.Graphics.FillRectangle(b, 0, 0, 4, Height);
    }
}

/// <summary>Roda do mouse so altera o valor com o campo focado (evita mudar sem querer ao rolar).</summary>
internal sealed class NoWheelNumeric : NumericUpDown
{
    private bool _armed;

    // Os cliques caem no texto interno, entao arma ao receber foco (clique ou Tab)
    protected override void OnEnter(EventArgs e) { _armed = true; base.OnEnter(e); }
    protected override void OnLeave(EventArgs e) { _armed = false; base.OnLeave(e); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_armed) base.OnMouseWheel(e);
        else if (e is HandledMouseEventArgs h) h.Handled = true;
    }
}
