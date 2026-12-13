// AtalhosVolume: atalhos globais de volume e mídia, funcionam com jogo em tela cheia.
// Compilar: csc /target:winexe /out:AtalhosVolume.exe AtalhosVolume.cs
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class Programa
{
    [STAThread]
    static void Main()
    {
        bool novo;
        using (var mutex = new System.Threading.Mutex(true, "AtalhosVolume_unico", out novo))
        {
            if (!novo) return; // já está rodando
            Application.EnableVisualStyles();
            Application.Run(new JanelaAtalhos());
        }
    }
}

class JanelaAtalhos : Form
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    const uint MOD_ALT = 1, MOD_CTRL = 2;
    const int WM_HOTKEY = 0x0312;
    const uint KEYUP = 2;

    // id -> (tecla do atalho, tecla de mídia enviada, descrição)
    static readonly object[][] Atalhos =
    {
        new object[] { (uint)Keys.Up,       (byte)0xAF, "Ctrl+Alt+↑   Aumentar volume" },
        new object[] { (uint)Keys.Down,     (byte)0xAE, "Ctrl+Alt+↓   Diminuir volume" },
        new object[] { (uint)Keys.End,      (byte)0xAD, "Ctrl+Alt+End   Mudo" },
        new object[] { (uint)Keys.Home,     (byte)0xB3, "Ctrl+Alt+Home   Play/Pause" },
        new object[] { (uint)Keys.PageDown, (byte)0xB0, "Ctrl+Alt+PgDn   Próxima faixa" },
        new object[] { (uint)Keys.PageUp,   (byte)0xB1, "Ctrl+Alt+PgUp   Faixa anterior" },
    };

    const string ChaveRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string NomeRun = "AtalhosVolume";

    NotifyIcon icone;

    public JanelaAtalhos()
    {
        ShowInTaskbar = false;
        WindowState = FormWindowState.Minimized;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        Opacity = 0;

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel("Atalhos:") { Font = new Font(menu.Font, FontStyle.Bold) });
        foreach (var a in Atalhos) menu.Items.Add(new ToolStripLabel((string)a[2]));
        menu.Items.Add(new ToolStripSeparator());
        var iniciar = new ToolStripMenuItem("Iniciar com o Windows") { Checked = IniciaComWindows() };
        iniciar.Click += (s, e) => { DefinirInicio(!iniciar.Checked); iniciar.Checked = IniciaComWindows(); };
        menu.Items.Add(iniciar);
        menu.Items.Add("Sair", null, (s, e) => { icone.Visible = false; Application.Exit(); });

        icone = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Atalhos de volume (Ctrl+Alt+↑/↓)",
            ContextMenuStrip = menu,
            Visible = true
        };
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Hide();
        string falhas = "";
        for (int i = 0; i < Atalhos.Length; i++)
            if (!RegisterHotKey(Handle, i + 1, MOD_CTRL | MOD_ALT, (uint)Atalhos[i][0]))
                falhas += "\n" + (string)Atalhos[i][2];
        if (falhas != "")
            icone.ShowBalloonTip(5000, "Alguns atalhos já estão em uso", falhas.Trim(), ToolTipIcon.Warning);
        else
            icone.ShowBalloonTip(3000, "Atalhos de volume ativos", "Ctrl+Alt+↑ / ↓ para o volume", ToolTipIcon.Info);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32() - 1;
            if (id >= 0 && id < Atalhos.Length)
            {
                byte vk = (byte)Atalhos[id][1];
                keybd_event(vk, 0, 0, UIntPtr.Zero);
                keybd_event(vk, 0, KEYUP, UIntPtr.Zero);
            }
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        for (int i = 0; i < Atalhos.Length; i++) UnregisterHotKey(Handle, i + 1);
        icone.Dispose();
        base.OnFormClosed(e);
    }

    static bool IniciaComWindows()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(ChaveRun))
            return k != null && k.GetValue(NomeRun) != null;
    }

    static void DefinirInicio(bool ligar)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(ChaveRun))
        {
            if (ligar) k.SetValue(NomeRun, "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue(NomeRun, false);
        }
    }
}
