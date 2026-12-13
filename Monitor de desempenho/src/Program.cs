using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MonitorDesempenho
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            bool novo;
            using (var mtx = new Mutex(true, "MonitorDesempenho_instancia_unica", out novo))
            {
                if (!novo)
                {
                    MessageBox.Show("O Monitor de desempenho já está aberto (ícone perto do relógio).\nCtrl+Shift+F9 abre as configurações.",
                        "Monitor de desempenho", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Registrar(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Registrar(e.ExceptionObject as Exception);
                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try { Application.Run(new App()); }
                catch (Exception ex) { Registrar(ex); }
            }
        }

        // erros vão para erro.log ao lado do programa
        public static void Registrar(Exception ex)
        {
            try
            {
                System.IO.File.AppendAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "erro.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + ex + "\r\n\r\n");
            }
            catch { }
        }
    }

    static class Icone
    {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public static Icon Criar()
        {
            using (var b = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var fundo = new SolidBrush(Color.FromArgb(20, 24, 30)))
                        g.FillRectangle(fundo, 1, 1, 30, 30);
                    var pts = new[] { new PointF(4, 24), new PointF(10, 18), new PointF(15, 21), new PointF(21, 9), new PointF(28, 13) };
                    var area = new List<PointF>(pts);
                    area.Add(new PointF(28, 29)); area.Add(new PointF(4, 29));
                    using (var a = new SolidBrush(Color.FromArgb(110, 118, 255, 3))) g.FillPolygon(a, area.ToArray());
                    using (var p = new Pen(Color.FromArgb(118, 255, 3), 2.6f)) g.DrawLines(p, pts);
                }
                IntPtr h = b.GetHicon();
                var ic = (Icon)Icon.FromHandle(h).Clone();
                DestroyIcon(h);
                return ic;
            }
        }
    }

    class App : ApplicationContext
    {
        readonly AppCfg cfg;
        readonly Hub hub = new Hub();
        readonly Overlay ov;
        readonly NotifyIcon bandeja;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly ToolStripMenuItem miVisivel, miMover, miOsd;
        Configuracoes janela;
        int pendente;
        bool saindo, osdLimpo;

        public App()
        {
            cfg = AppCfg.Carregar();
            hub.Intervalo = Limitar(cfg.Intervalo, 250, 5000);

            menu.Items.Add("Configurações…   Ctrl+Shift+F9", null, (s, e) => AbrirConfig());
            miVisivel = new ToolStripMenuItem("Mostrar overlay   Ctrl+Shift+F10", null, (s, e) => Atalho(2));
            miMover = new ToolStripMenuItem("Destravar para mover   Ctrl+Shift+F11", null, (s, e) => Atalho(3));
            miOsd = new ToolStripMenuItem("Mostrar dentro do jogo (RTSS)", null, (s, e) => { cfg.OsdRtss = !cfg.OsdRtss; Aplicar(); });
            menu.Items.Add(miVisivel);
            menu.Items.Add(miMover);
            menu.Items.Add(miOsd);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Sair", null, (s, e) => Sair());
            menu.Opening += (s, e) => AtualizarMenu();

            bandeja = new NotifyIcon
            {
                Icon = Icone.Criar(),
                Text = "Monitor de desempenho",
                ContextMenuStrip = menu,
                Visible = true
            };
            bandeja.MouseDoubleClick += (s, e) => AbrirConfig();

            ov = new Overlay(cfg, hub);
            ov.MenuDireito = menu;
            ov.Atalho += Atalho;
            ov.Movido += () => cfg.Salvar();
            ov.PedirConfig += AbrirConfig;
            var forcar = ov.Handle;  // cria a janela (e registra os atalhos) já agora

            hub.Atualizado += () =>
            {
                if (saindo || Interlocked.Exchange(ref pendente, 1) == 1) return;
                try { ov.BeginInvoke((Action)Tick); } catch { pendente = 0; }
            };
            hub.Iniciar();
            AplicarInicioWindows();
        }

        static int Limitar(int v, int a, int b) { return Math.Max(a, Math.Min(b, v)); }

        void Tick()
        {
            pendente = 0;
            if (saindo) return;
            if (!cfg.Inicializado) CriarPadrao();
            ov.Desenhar();
            if (!cfg.OsdRtss && !osdLimpo)
            {
                // tira texto que tenha sobrado no RTSS se o programa foi fechado à força
                lock (hub.Trava) hub.Rtss.LimparOsd();
                osdLimpo = hub.Rtss.Ativa;
            }
            if (cfg.OsdRtss)
            {
                string t;
                lock (hub.Trava) { t = TextoOsd(); hub.Rtss.EscreverOsd(t); }
            }
            if (janela != null && !janela.IsDisposed && janela.Visible) janela.AtualizarValores();
        }

        string TextoOsd()
        {
            var sb = new StringBuilder();
            bool horizontal = cfg.Disposicao == Disposicao.Horizontal;
            foreach (var m in cfg.Modulos)
            {
                var s = hub.Achar(m.SensorId);
                string val = s == null ? "n/d" : s.Formatar(m.Casas);
                string un = !string.IsNullOrEmpty(m.Unidade) ? m.Unidade : (s == null || s.Texto != null || !s.Valido ? "" : s.Unidade);
                var c = Overlay.EmAlerta(m, s) ? Color.FromArgb(255, 90, 90) : cfg.CorValor;
                if (sb.Length > 0) sb.Append(horizontal ? "   " : "\n");
                string rot = (m.Rotulo ?? "").Replace("↓", "v").Replace("↑", "^");  // o RTSS só aceita ANSI
                sb.AppendFormat("<C={0:X6}>{1}<C> <C={2:X6}>{3}<C>", m.Cor.ToArgb() & 0xFFFFFF, rot, c.ToArgb() & 0xFFFFFF, val);
                if (un.Length > 0) sb.Append("<S=70> " + un + "<S>");
            }
            return sb.ToString();
        }

        void Atalho(int id)
        {
            switch (id)
            {
                case 1: AbrirConfig(); return;
                case 2: cfg.Visivel = !cfg.Visivel; break;
                case 3: cfg.Travado = !cfg.Travado; break;
            }
            Aplicar();
            cfg.Salvar();
        }

        void AtualizarMenu()
        {
            miVisivel.Checked = cfg.Visivel;
            miMover.Checked = !cfg.Travado;
            miOsd.Checked = cfg.OsdRtss;
            miOsd.Enabled = hub.Rtss.Ativa || cfg.OsdRtss;
        }

        // aplica mudanças feitas no menu, atalhos ou na janela de configurações
        void Aplicar()
        {
            hub.Intervalo = Limitar(cfg.Intervalo, 250, 5000);
            ov.AplicarTravado();
            if (!cfg.OsdRtss) lock (hub.Trava) hub.Rtss.LimparOsd();
            AplicarInicioWindows();
            AtualizarMenu();
            ov.Desenhar();
        }

        void AplicarInicioWindows()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (cfg.IniciarComWindows) k.SetValue("MonitorDesempenho", "\"" + Application.ExecutablePath + "\"");
                    else if (k.GetValue("MonitorDesempenho") != null) k.DeleteValue("MonitorDesempenho");
                }
            }
            catch { }
        }

        void AbrirConfig()
        {
            if (janela == null || janela.IsDisposed)
            {
                janela = new Configuracoes(cfg, hub, Aplicar);
                janela.Show();
            }
            if (janela.WindowState == FormWindowState.Minimized) janela.WindowState = FormWindowState.Normal;
            janela.Activate();
        }

        // primeira execução: monta um overlay parecido com o do Afterburner com o que existir no PC
        void CriarPadrao()
        {
            lock (hub.Trava)
            {
                var mods = cfg.Modulos;
                Action<string, string, Modo, Color, double> add = (id, rot, modo, cor, alerta) =>
                {
                    var s = hub.Achar(id);
                    if (s == null) return;
                    var m = Configuracoes.NovoModulo(s, mods.Count);
                    m.Rotulo = rot; m.Modo = modo; m.Cor = cor; m.Alerta = alerta;
                    mods.Add(m);
                };
                Color fps = Color.FromArgb(0xFF, 0xEB, 0x3B), cpu = Color.FromArgb(0x4F, 0xC3, 0xF7),
                      gpu = Color.FromArgb(0x76, 0xFF, 0x03), ram = Color.FromArgb(0xFF, 0xB7, 0x4D),
                      rede = Color.FromArgb(0xCE, 0x93, 0xD8), cinza = Color.FromArgb(0xB0, 0xBE, 0xC5);

                if (hub.Rtss.Ativa) add("rtss.fps", "FPS", Modo.Mini, fps, 0);
                add("win.cpu", "CPU", Modo.Grafico, cpu, 0);
                string tempCpu = AcharTempCpu();
                if (tempCpu != null) add(tempCpu, "CPU temp", Modo.Numero, cpu, 85);
                add("win.cpu.clock", "CPU clock", Modo.Numero, cpu, 0);
                add("nv0.uso", "GPU", Modo.Grafico, gpu, 0);
                add("nv0.temp", "GPU temp", Modo.Numero, gpu, 80);
                add("nv0.clock", "GPU clock", Modo.Numero, gpu, 0);
                var pot = hub.Achar("nv0.pot");
                if (pot != null && pot.Valido) add("nv0.pot", "GPU potência", Modo.Numero, gpu, 0);
                else
                {
                    // algumas placas não informam a potência pelo NVML; o HWiNFO costuma ter
                    string hwPot = AcharHwinfo(5, "gpu", new[] { "gpu power", "potência (total)", "power (total)", "board power" });
                    if (hwPot != null) add(hwPot, "GPU potência", Modo.Numero, gpu, 0);
                }
                add("nv0.vram", "VRAM", Modo.Mini, gpu, 0);
                add("win.ram.uso", "RAM", Modo.Mini, ram, 0);
                add("win.rede.down", "Rede ↓", Modo.Mini, rede, 0);
                add("win.rede.up", "Rede ↑", Modo.Mini, rede, 0);
                add("win.hora", "Hora", Modo.Numero, cinza, 0);
                cfg.Inicializado = true;
            }
            cfg.Salvar();
        }

        // temperatura da CPU vinda do HWiNFO (o Windows sozinho não informa)
        string AcharTempCpu()
        {
            return AcharHwinfo(1, "cpu", new[] { "cpu package", "pacote da cpu", "pacote de cpu", "pacote do cpu", "cpu (tctl" })
                ?? AcharHwinfo(1, "cpu", new[] { "core max", "núcleo máx", "nucleo max", "máx. do núcleo" });
        }

        // procura no HWiNFO uma leitura do tipo dado, num sensor cujo nome contém "grupo",
        // com rótulo contendo um dos textos (inglês ou português)
        string AcharHwinfo(int tipo, string grupo, string[] rotulos)
        {
            foreach (var r in rotulos)
                foreach (var f in hub.Fontes)
                {
                    if (!(f is FonteHwinfo)) continue;
                    foreach (var s in f.Sensores)
                        if (s.Tipo == tipo && s.Valido && s.Grupo.ToLowerInvariant().Contains(grupo) &&
                            s.Nome.ToLowerInvariant().Contains(r))
                            return s.Id;
                }
            return null;
        }

        void Sair()
        {
            saindo = true;
            cfg.Salvar();
            try { lock (hub.Trava) hub.Rtss.LimparOsd(); } catch { }
            hub.Parar();
            bandeja.Visible = false;
            bandeja.Dispose();
            if (janela != null && !janela.IsDisposed) janela.Close();
            ov.Close();
            ExitThread();
        }
    }
}
