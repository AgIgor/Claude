// NTC na bandeja: mostra na barra de tarefas do Windows a temperatura que o
// Arduino manda pela serial (linhas "A: 669.0  2700 ohm  25.00 C   |   B: ...").
// Um ícone por sensor, com o número desenhado nele; a dica mostra o valor exato.
// Compila com o csc do .NET Framework que já vem no Windows (veja compilar.bat).
// Escrito em C# 5 (o csc do Framework não aceita sintaxe mais nova).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Programa
{
    [STAThread]
    static void Main()
    {
        bool novo;
        using (var mtx = new Mutex(true, "NtcBandeja_unico", out novo))
        {
            if (!novo) return; // já está aberto
            Application.EnableVisualStyles();
            Application.Run(new Bandeja());
        }
    }
}

class Leitura
{
    public bool Ok;          // false = ABERTO/CURTO
    public string Falha;     // "ABERTO" ou "CURTO"
    public double Ohm, Graus;
    public DateTime Quando;
}

class Bandeja : ApplicationContext
{
    const string CHAVE = @"Software\NtcBandeja";
    const string RUN = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static readonly Regex RX = new Regex(
        @"([AB]):\s+[\d.]+\s+(?:(\d+)\s+ohm\s+(-?[\d.]+)\s+C|(ABERTO|CURTO))",
        RegexOptions.Compiled);

    readonly object trava = new object();
    readonly Dictionary<string, Leitura> leituras = new Dictionary<string, Leitura>();
    string status = "Procurando o Arduino...";
    string portaAtual = null;

    string portaEscolhida;   // null = automático
    bool pausado = false;
    volatile bool rodando = true;
    Thread leitor;

    readonly NotifyIcon iconeA, iconeB;
    readonly System.Windows.Forms.Timer relogio;
    readonly string[] nomes = { "A", "B" };
    readonly string[] ultimoDesenho = { null, null };

    public Bandeja()
    {
        portaEscolhida = LerConfig("Porta", null);

        iconeA = new NotifyIcon { Visible = LerConfig("MostrarA", "1") == "1" };
        iconeB = new NotifyIcon { Visible = LerConfig("MostrarB", "1") == "1" };
        if (!iconeA.Visible && !iconeB.Visible) iconeA.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Opening += (s, e) => MontarMenu(menu);
        MontarMenu(menu);
        iconeA.ContextMenuStrip = menu;
        iconeB.ContextMenuStrip = menu;
        iconeA.DoubleClick += (s, e) => MostrarResumo();
        iconeB.DoubleClick += (s, e) => MostrarResumo();

        relogio = new System.Windows.Forms.Timer { Interval = 500 };
        relogio.Tick += (s, e) => Atualizar();
        relogio.Start();
        Atualizar();

        leitor = new Thread(LoopSerial) { IsBackground = true, Name = "serial" };
        leitor.Start();
    }

    // ---------- serial (thread separada) ----------

    void LoopSerial()
    {
        while (rodando)
        {
            if (pausado) { DefinirStatus("Pausado (porta liberada)", null); Thread.Sleep(500); continue; }

            var candidatas = new List<string>();
            if (portaEscolhida != null) candidatas.Add(portaEscolhida);
            else
            {
                string ultima = LerConfig("UltimaPorta", null);
                if (ultima != null) candidatas.Add(ultima);
                foreach (var p in SerialPort.GetPortNames())
                    if (!candidatas.Contains(p)) candidatas.Add(p);
            }

            bool achou = false;
            foreach (var nome in candidatas)
            {
                if (!rodando || pausado) break;
                DefinirStatus("Procurando o Arduino em " + nome + "...", null);
                if (LerPorta(nome)) { achou = true; break; }
            }
            if (!achou) { DefinirStatus(portaEscolhida != null ? "Sem dados em " + portaEscolhida : "Arduino não encontrado", null); Esperar(3000); }
        }
    }

    // Abre a porta e lê enquanto vierem linhas válidas. Devolve true se chegou a receber alguma.
    bool LerPorta(string nome)
    {
        SerialPort sp = null;
        bool recebeu = false;
        try
        {
            sp = new SerialPort(nome, 115200) { ReadTimeout = 500, NewLine = "\n", DtrEnable = true };
            sp.Open();
            DateTime limite = DateTime.Now.AddSeconds(5); // o Nano reinicia ao abrir a porta
            while (rodando && !pausado)
            {
                string linha;
                try { linha = sp.ReadLine(); }
                catch (TimeoutException)
                {
                    if (DateTime.Now > limite) break; // ficou mudo
                    continue;
                }
                var ms = RX.Matches(linha);
                if (ms.Count == 0) continue;
                foreach (Match m in ms)
                {
                    var l = new Leitura { Quando = DateTime.Now };
                    if (m.Groups[4].Success) { l.Ok = false; l.Falha = m.Groups[4].Value; }
                    else
                    {
                        l.Ok = true;
                        l.Ohm = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                        l.Graus = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    }
                    lock (trava) leituras[m.Groups[1].Value] = l;
                }
                if (!recebeu) { recebeu = true; SalvarConfig("UltimaPorta", nome); }
                DefinirStatus(null, nome);
                limite = DateTime.Now.AddSeconds(5);
            }
        }
        catch (Exception) { /* porta ocupada, sumiu ou não abre */ }
        finally { if (sp != null) try { sp.Close(); } catch { } }
        if (recebeu) DefinirStatus("Conexão perdida com " + nome, null);
        return recebeu;
    }

    void DefinirStatus(string s, string porta)
    {
        lock (trava) { status = s; portaAtual = porta; if (s != null) leituras.Clear(); }
    }

    void Esperar(int ms)
    {
        for (int i = 0; i < ms / 100 && rodando && !pausado; i++) Thread.Sleep(100);
    }

    // ---------- ícones (thread da interface) ----------

    void Atualizar()
    {
        string st, porta;
        var copia = new Dictionary<string, Leitura>();
        lock (trava)
        {
            st = status; porta = portaAtual;
            foreach (var kv in leituras) copia[kv.Key] = kv.Value;
        }
        var icones = new[] { iconeA, iconeB };
        for (int i = 0; i < 2; i++)
        {
            Leitura l;
            copia.TryGetValue(nomes[i], out l);
            string texto, dica;
            if (st != null || l == null)
            {
                texto = "?";
                dica = "NTC " + nomes[i] + ": " + (st ?? "aguardando...");
            }
            else if (!l.Ok)
            {
                texto = "--";
                dica = "NTC " + nomes[i] + ": " + l.Falha + " (" + porta + ")";
            }
            else
            {
                texto = Math.Round(l.Graus).ToString(CultureInfo.InvariantCulture);
                dica = string.Format(CultureInfo.GetCultureInfo("pt-BR"),
                    "NTC {0}: {1:0.0} °C\n{2:0} Ω · {3}", nomes[i], l.Graus, l.Ohm, porta);
            }
            if (dica.Length > 63) dica = dica.Substring(0, 63);
            icones[i].Text = dica;

            Color cor = BarraClara() ? Color.Black : Color.White;
            string chave = texto + "|" + cor.ToArgb();
            if (chave != ultimoDesenho[i])
            {
                ultimoDesenho[i] = chave;
                TrocarIcone(icones[i], DesenharIcone(texto, cor));
            }
        }
    }

    // Tema da barra de tarefas: texto preto na barra clara, branco na escura (como o relógio).
    static bool BarraClara()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
        {
            object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
            return v is int && (int)v == 1;
        }
    }

    // Só o número, sem fundo, em Segoe UI negrito com pixels cheios (sem suavização):
    // num ícone de 16 px a fonte fina com suavização fica apagada.
    static Icon DesenharIcone(string texto, Color cor)
    {
        int lado = Math.Max(16, SystemInformation.SmallIconSize.Width);
        using (var bmp = new Bitmap(lado, lado, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        using (var sf = new StringFormat(StringFormat.GenericTypographic))
        using (var pincel = new SolidBrush(cor))
        {
            g.Clear(Color.Transparent);
            g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;

            const string nomeFonte = "Segoe UI";
            float px = lado * 14f / 16f;
            Font f = new Font(nomeFonte, px, FontStyle.Bold, GraphicsUnit.Pixel);
            while (px > 7 && g.MeasureString(texto, f, 1000, sf).Width > lado + 0.5f)
            {
                f.Dispose();
                px -= 0.5f;
                f = new Font(nomeFonte, px, FontStyle.Bold, GraphicsUnit.Pixel);
            }
            g.DrawString(texto, f, pincel, new RectangleF(-lado, 0, lado * 3, lado), sf);
            f.Dispose();

            IntPtr h = bmp.GetHicon();
            var ic = (Icon)Icon.FromHandle(h).Clone();
            DestroyIcon(h);
            return ic;
        }
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr h);

    static void TrocarIcone(NotifyIcon ni, Icon novo)
    {
        var velho = ni.Icon;
        ni.Icon = novo;
        if (velho != null) velho.Dispose();
    }

    void MostrarResumo()
    {
        var sb = new System.Text.StringBuilder();
        Atualizar();
        sb.AppendLine(iconeA.Text);
        sb.AppendLine();
        sb.AppendLine(iconeB.Text);
        MessageBox.Show(sb.ToString(), "Temperatura NTC", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ---------- menu ----------

    void MontarMenu(ContextMenuStrip menu)
    {
        menu.Items.Clear();

        var portas = new ToolStripMenuItem("Porta serial");
        var auto = new ToolStripMenuItem("Automático") { Checked = portaEscolhida == null };
        auto.Click += (s, e) => EscolherPorta(null);
        portas.DropDownItems.Add(auto);
        portas.DropDownItems.Add(new ToolStripSeparator());
        foreach (var p in SerialPort.GetPortNames())
        {
            string nome = p;
            var it = new ToolStripMenuItem(nome) { Checked = nome == portaEscolhida };
            it.Click += (s, e) => EscolherPorta(nome);
            portas.DropDownItems.Add(it);
        }
        menu.Items.Add(portas);

        var pausa = new ToolStripMenuItem("Pausar (liberar a porta para gravar)") { Checked = pausado };
        pausa.Click += (s, e) => { pausado = !pausado; };
        menu.Items.Add(pausa);

        menu.Items.Add(new ToolStripSeparator());
        var mA = new ToolStripMenuItem("Mostrar sensor A") { Checked = iconeA.Visible };
        mA.Click += (s, e) => AlternarSensor(iconeA, iconeB, "MostrarA");
        var mB = new ToolStripMenuItem("Mostrar sensor B") { Checked = iconeB.Visible };
        mB.Click += (s, e) => AlternarSensor(iconeB, iconeA, "MostrarB");
        menu.Items.Add(mA);
        menu.Items.Add(mB);

        var ini = new ToolStripMenuItem("Iniciar com o Windows") { Checked = IniciaComWindows() };
        ini.Click += (s, e) => DefinirInicio(!IniciaComWindows());
        menu.Items.Add(ini);

        menu.Items.Add(new ToolStripSeparator());
        var sair = new ToolStripMenuItem("Sair");
        sair.Click += (s, e) => Sair();
        menu.Items.Add(sair);
    }

    void EscolherPorta(string nome)
    {
        portaEscolhida = nome;
        SalvarConfig("Porta", nome);
        // força reconectar: pausa rápida faz LerPorta sair do laço
        pausado = true;
        ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(700); pausado = false; });
    }

    void AlternarSensor(NotifyIcon este, NotifyIcon outro, string chave)
    {
        if (este.Visible && !outro.Visible) return; // sempre deixa pelo menos um
        este.Visible = !este.Visible;
        SalvarConfig(chave, este.Visible ? "1" : "0");
    }

    static bool IniciaComWindows()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RUN))
            return k != null && k.GetValue("NtcBandeja") != null;
    }

    static void DefinirInicio(bool ligar)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RUN))
        {
            if (ligar) k.SetValue("NtcBandeja", "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue("NtcBandeja", false);
        }
    }

    static string LerConfig(string nome, string padrao)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(CHAVE))
        {
            var v = k == null ? null : k.GetValue(nome) as string;
            return v ?? padrao;
        }
    }

    static void SalvarConfig(string nome, string valor)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(CHAVE))
        {
            if (valor == null) k.DeleteValue(nome, false);
            else k.SetValue(nome, valor);
        }
    }

    void Sair()
    {
        rodando = false;
        relogio.Stop();
        iconeA.Visible = false;
        iconeB.Visible = false;
        leitor.Join(1500);
        ExitThread();
    }
}
