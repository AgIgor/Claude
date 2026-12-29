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
        readonly EnvioTablet tablet;
        readonly Overlay ov;
        readonly NotifyIcon bandeja;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly ToolStripMenuItem miVisivel, miMover, miOsd, miIniciar, miTablet, miParear, miDesparear;
        Configuracoes janela;
        int pendente;
        bool saindo, osdLimpo;

        public App()
        {
            cfg = AppCfg.Carregar();
            tablet = new EnvioTablet(hub);
            AplicarIntervalo();

            menu.Items.Add("Configurações…   Ctrl+Shift+F9", null, (s, e) => AbrirConfig());
            miVisivel = new ToolStripMenuItem("Mostrar overlay   Ctrl+Shift+F10", null, (s, e) => Atalho(2));
            miMover = new ToolStripMenuItem("Destravar para mover   Ctrl+Shift+F11", null, (s, e) => Atalho(3));
            miOsd = new ToolStripMenuItem("Mostrar dentro do jogo (RTSS)", null, (s, e) => { cfg.OsdRtss = !cfg.OsdRtss; Aplicar(); });
            miTablet = new ToolStripMenuItem("Enviar para o tablet", null, (s, e) => { cfg.Tablet = !cfg.Tablet; Aplicar(); cfg.Salvar(); });
            menu.Items.Add(miVisivel);
            menu.Items.Add(miMover);
            menu.Items.Add(miOsd);
            menu.Items.Add(miTablet);
            miParear = new ToolStripMenuItem("Parear os botões do tablet…", null, (s, e) => Parear());
            miDesparear = new ToolStripMenuItem("Remover pareamento do tablet", null, (s, e) => { tablet.Chave = null; cfg.TabletChave = ""; cfg.Salvar(); });
            menu.Items.Add(miParear);
            menu.Items.Add(miDesparear);
            menu.Items.Add("Cidade do clima…", null, (s, e) => EscolherClima());
            menu.Items.Add(new ToolStripSeparator());
            miIniciar = new ToolStripMenuItem("Iniciar com o Windows", null, (s, e) => { cfg.IniciarComWindows = !cfg.IniciarComWindows; Aplicar(); cfg.Salvar(); });
            menu.Items.Add(miIniciar);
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
            tablet.Mudou += AplicarIntervalo;
            tablet.CodigoPar += c => { try { ov.BeginInvoke((Action)(() => ConfirmarPar(c))); } catch { } };
            tablet.Chave = Pareamento.Abrir(cfg.TabletChave);
            ConfigurarTablet();
            hub.Iniciar();
            AplicarInicioWindows();
        }

        void ConfigurarTablet()
        {
            tablet.Clima.Escolher(cfg.Tablet && !string.IsNullOrEmpty(cfg.ClimaNome) ? new Clima.Lugar { Nome = cfg.ClimaNome, Lat = cfg.ClimaLat, Lon = cfg.ClimaLon } : null);
            tablet.AlertaCpu = cfg.TabletAlertaCpu; tablet.AlertaGpu = cfg.TabletAlertaGpu;
            tablet.Configurar(cfg.Tablet, cfg.TabletIp);
        }

        void EscolherClima()
        {
            using (var f = new EscolherCidade(cfg.ClimaNome))
            {
                if (f.ShowDialog() != DialogResult.OK || f.Lugar == null) return;
                cfg.ClimaNome = f.Lugar.Nome; cfg.ClimaLat = f.Lugar.Lat; cfg.ClimaLon = f.Lugar.Lon;
                cfg.Salvar();
                ConfigurarTablet();
            }
        }

        void Parear()
        {
            if (tablet.AceitaControle) { tablet.Parear(); return; }
            MessageBox.Show(tablet.Conectado
                ? "O app do tablet é de uma versão antiga. Instale a nova (Instalar.bat na pasta Galaxy Tab) e tente de novo."
                : "O tablet não está conectado. Abra o Painel PC nele e tente de novo.",
                "Parear o tablet", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void ConfirmarPar(string codigo)
        {
            bool sim = MessageBox.Show("O tablet mostra este código?\n\n        " + codigo.Insert(3, " ") +
                "\n\nSe for igual, ele poderá mudar o volume, o microfone e a música deste PC.\nSe for diferente, escolha Não.",
                "Parear o tablet", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            tablet.ResponderPar(sim);
            if (sim) { cfg.TabletChave = Pareamento.Guardar(tablet.Chave); cfg.Salvar(); }
        }

        // com o tablet conectado, lê pelo menos duas vezes por segundo
        void AplicarIntervalo()
        {
            int i = Limitar(cfg.Intervalo, 250, 5000);
            hub.Intervalo = tablet.Conectado ? Math.Min(i, EnvioTablet.IntervaloMs) : i;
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
            miIniciar.Checked = cfg.IniciarComWindows;
            miOsd.Enabled = hub.Rtss.Ativa || cfg.OsdRtss;
            miTablet.Checked = cfg.Tablet;
            miParear.Enabled = cfg.Tablet;
            miDesparear.Visible = tablet.Chave != null;
            miTablet.Text = "Enviar para o tablet" + (cfg.Tablet ? "   (" + tablet.Estado + ")" : "");
        }

        // aplica mudanças feitas no menu, atalhos ou na janela de configurações
        void Aplicar()
        {
            AplicarIntervalo();
            ConfigurarTablet();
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
                string tempCpu = hub.AcharTempCpu();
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
                    string hwPot = hub.AcharPotGpu();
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

        void Sair()
        {
            saindo = true;
            cfg.Salvar();
            try { lock (hub.Trava) hub.Rtss.LimparOsd(); } catch { }
            tablet.Parar();
            hub.Parar();
            bandeja.Visible = false;
            bandeja.Dispose();
            if (janela != null && !janela.IsDisposed) janela.Close();
            ov.Close();
            ExitThread();
        }
    }
}
