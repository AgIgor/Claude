// Desligar com Timer - agenda desligar/reiniciar/hibernar/suspender o Windows.
// Compilar: build.bat (usa o csc do .NET Framework 4, já presente no Windows)
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}

class MainForm : Form
{
    [DllImport("powrprof.dll", SetLastError = true)]
    static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    readonly string[] acoes = { "Desligar", "Reiniciar", "Hibernar", "Suspender" };

    ComboBox cbAcao;
    RadioButton rbDaqui, rbAs;
    NumericUpDown nuHoras, nuMin;
    DateTimePicker dtHora;
    CheckBox chkForcar;
    Button btIniciar, btCancelar;
    Label lbContagem, lbAlvo;
    NotifyIcon tray;
    Timer tick;

    DateTime? alvo;
    string acaoAgendada;
    bool avisou1min, avisou5min, saindo;

    public MainForm()
    {
        Text = "Desligar com Timer";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(340, 330);
        Font = new Font("Segoe UI", 9.5f);
        Icon = SystemIcons.Shield;

        var lb1 = new Label { Text = "Ação:", Location = new Point(16, 18), AutoSize = true };
        cbAcao = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(110, 14), Width = 210 };
        cbAcao.Items.AddRange(acoes);
        cbAcao.SelectedIndex = 0;

        rbDaqui = new RadioButton { Text = "Daqui a", Location = new Point(16, 56), AutoSize = true, Checked = true };
        nuHoras = new NumericUpDown { Location = new Point(110, 54), Width = 55, Maximum = 99 };
        var lbH = new Label { Text = "h", Location = new Point(168, 57), AutoSize = true };
        nuMin = new NumericUpDown { Location = new Point(190, 54), Width = 55, Maximum = 59, Value = 30 };
        var lbM = new Label { Text = "min", Location = new Point(248, 57), AutoSize = true };

        rbAs = new RadioButton { Text = "Às", Location = new Point(16, 92), AutoSize = true };
        dtHora = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true,
            Location = new Point(110, 90), Width = 80, Value = DateTime.Now.AddHours(1)
        };
        dtHora.ValueChanged += delegate { rbAs.Checked = true; };
        nuHoras.ValueChanged += delegate { rbDaqui.Checked = true; };
        nuMin.ValueChanged += delegate { rbDaqui.Checked = true; };

        // Atalhos rápidos
        int x = 16;
        foreach (int m in new[] { 15, 30, 60, 90, 120 })
        {
            int mm = m;
            var b = new Button { Text = m < 60 ? m + "m" : (m / 60.0).ToString("0.#") + "h", Location = new Point(x, 126), Size = new Size(58, 28) };
            b.Click += delegate { nuHoras.Value = mm / 60; nuMin.Value = mm % 60; rbDaqui.Checked = true; };
            Controls.Add(b);
            x += 62;
        }

        chkForcar = new CheckBox { Text = "Forçar fechamento de programas", Location = new Point(16, 166), AutoSize = true };

        btIniciar = new Button { Text = "Agendar", Location = new Point(16, 198), Size = new Size(148, 34) };
        btCancelar = new Button { Text = "Cancelar", Location = new Point(172, 198), Size = new Size(148, 34), Enabled = false };
        btIniciar.Click += delegate { Agendar(); };
        btCancelar.Click += delegate { Cancelar(); };

        lbContagem = new Label
        {
            Text = "--:--:--", Location = new Point(16, 244), Size = new Size(304, 44),
            TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 22f, FontStyle.Bold)
        };
        lbAlvo = new Label
        {
            Text = "Nada agendado", Location = new Point(16, 292), Size = new Size(304, 22),
            TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DimGray
        };

        Controls.AddRange(new Control[] { lb1, cbAcao, rbDaqui, nuHoras, lbH, nuMin, lbM, rbAs, dtHora,
            chkForcar, btIniciar, btCancelar, lbContagem, lbAlvo });

        // Bandeja
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, delegate { Mostrar(); });
        menu.Items.Add("+10 minutos", null, delegate { Adiar(10); });
        menu.Items.Add("Cancelar agendamento", null, delegate { Cancelar(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, delegate { saindo = true; Close(); });
        tray = new NotifyIcon { Icon = SystemIcons.Shield, Text = "Desligar com Timer", Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += delegate { Mostrar(); };

        tick = new Timer { Interval = 500 };
        tick.Tick += delegate { Atualizar(); };
        tick.Start();
    }

    void Mostrar()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    void Agendar()
    {
        DateTime t;
        if (rbDaqui.Checked)
        {
            var dur = TimeSpan.FromHours((double)nuHoras.Value) + TimeSpan.FromMinutes((double)nuMin.Value);
            if (dur.TotalMinutes < 1) { MessageBox.Show(this, "Escolha pelo menos 1 minuto."); return; }
            t = DateTime.Now + dur;
        }
        else
        {
            t = DateTime.Today.Add(dtHora.Value.TimeOfDay);
            t = t.AddSeconds(-t.Second);
            if (t <= DateTime.Now) t = t.AddDays(1); // horário já passou hoje -> amanhã
        }

        alvo = t;
        acaoAgendada = (string)cbAcao.SelectedItem;
        avisou1min = avisou5min = false;
        btCancelar.Enabled = true;
        btIniciar.Text = "Reagendar";
        string quando = (t.Date == DateTime.Today ? "hoje" : "amanhã") + " às " + t.ToString("HH:mm");
        lbAlvo.Text = acaoAgendada + " " + quando;
        tray.ShowBalloonTip(3000, "Agendado", acaoAgendada + " " + quando + ".\nO programa continua na bandeja.", ToolTipIcon.Info);
        Hide();
    }

    void Cancelar()
    {
        if (alvo == null) return;
        alvo = null;
        btCancelar.Enabled = false;
        btIniciar.Text = "Agendar";
        lbAlvo.Text = "Nada agendado";
        lbContagem.Text = "--:--:--";
        tray.Text = "Desligar com Timer";
        tray.ShowBalloonTip(2000, "Cancelado", "Agendamento cancelado.", ToolTipIcon.Info);
    }

    void Adiar(int minutos)
    {
        if (alvo == null) return;
        alvo = alvo.Value.AddMinutes(minutos);
        avisou1min = avisou5min = false;
        lbAlvo.Text = acaoAgendada + " às " + alvo.Value.ToString("HH:mm");
        tray.ShowBalloonTip(2000, "Adiado", acaoAgendada + " às " + alvo.Value.ToString("HH:mm"), ToolTipIcon.Info);
    }

    void Atualizar()
    {
        if (alvo == null) return;
        var resta = alvo.Value - DateTime.Now;
        if (resta < TimeSpan.Zero) resta = TimeSpan.Zero;
        string txt = string.Format("{0:00}:{1:00}:{2:00}", (int)resta.TotalHours, resta.Minutes, resta.Seconds);
        lbContagem.Text = txt;
        tray.Text = acaoAgendada + " em " + txt;

        if (!avisou5min && resta.TotalSeconds <= 300 && resta.TotalSeconds > 60)
        {
            avisou5min = true;
            tray.ShowBalloonTip(5000, acaoAgendada + " em 5 minutos", "Clique com o botão direito no ícone para adiar ou cancelar.", ToolTipIcon.Warning);
        }
        if (!avisou1min && resta.TotalSeconds <= 60)
        {
            avisou1min = true;
            AvisoFinal();
            return;
        }
        if (resta == TimeSpan.Zero) Executar();
    }

    // Janela no topo com contagem de 60 s e opções de cancelar/adiar
    void AvisoFinal()
    {
        var f = new Form
        {
            Text = acaoAgendada + " em breve", FormBorderStyle = FormBorderStyle.FixedDialog, TopMost = true,
            StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(320, 130),
            MaximizeBox = false, MinimizeBox = false, Font = Font, ShowInTaskbar = true
        };
        var lb = new Label { Location = new Point(10, 12), Size = new Size(300, 50), TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 12f) };
        var bAgora = new Button { Text = "Agora", Location = new Point(10, 80), Size = new Size(95, 34) };
        var bAdiar = new Button { Text = "+10 min", Location = new Point(112, 80), Size = new Size(95, 34) };
        var bCanc = new Button { Text = "Cancelar", Location = new Point(214, 80), Size = new Size(95, 34) };
        f.Controls.AddRange(new Control[] { lb, bAgora, bAdiar, bCanc });

        var t = new Timer { Interval = 250 };
        t.Tick += delegate
        {
            if (alvo == null) { f.Close(); return; }
            var r = alvo.Value - DateTime.Now;
            if (r.TotalSeconds <= 0) { f.Close(); Executar(); return; }
            lb.Text = acaoAgendada + " em " + Math.Ceiling(r.TotalSeconds) + " s";
        };
        f.FormClosed += delegate { t.Stop(); t.Dispose(); };
        bAgora.Click += delegate { f.Close(); Executar(); };
        bAdiar.Click += delegate { Adiar(10); f.Close(); };
        bCanc.Click += delegate { Cancelar(); f.Close(); };
        tick.Stop();           // o timer da janela de aviso assume
        f.FormClosed += delegate { if (!tick.Enabled) tick.Start(); };
        t.Start();
        f.Show();
        System.Media.SystemSounds.Exclamation.Play();
    }

    void Executar()
    {
        if (alvo == null) return;
        string acao = acaoAgendada;
        bool forcar = chkForcar.Checked;
        alvo = null;
        btCancelar.Enabled = false;
        btIniciar.Text = "Agendar";
        lbAlvo.Text = "Nada agendado";
        lbContagem.Text = "--:--:--";

        try
        {
            switch (acao)
            {
                case "Desligar": Shutdown("/s /t 0" + (forcar ? " /f" : "")); break;
                case "Reiniciar": Shutdown("/r /t 0" + (forcar ? " /f" : "")); break;
                case "Hibernar": SetSuspendState(true, forcar, false); break;
                case "Suspender": SetSuspendState(false, forcar, false); break;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Falha ao executar: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    static void Shutdown(string args)
    {
        Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Fechar a janela com algo agendado só esconde na bandeja
        if (!saindo && alvo != null && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            tray.ShowBalloonTip(2000, "Continua agendado", "Use Sair no ícone da bandeja para encerrar.", ToolTipIcon.Info);
            return;
        }
        tray.Visible = false;
        base.OnFormClosing(e);
    }
}
