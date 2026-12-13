using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorDesempenho
{
    // Janela sem borda, sempre por cima, com transparência por pixel (UpdateLayeredWindow).
    public class Overlay : Form
    {
        readonly AppCfg cfg;
        readonly Hub hub;
        public event Action<int> Atalho;
        public event Action Movido;
        public event Action PedirConfig;
        public ContextMenuStrip MenuDireito;

        Font fonte, fontePeq;
        string fonteChave;
        float escala = 1;
        DateTime ultimoTopo;

        public Overlay(AppCfg c, Hub h)
        {
            cfg = c; hub = h;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(cfg.X, cfg.Y);
            Size = new Size(10, 10);
            Text = "Monitor de desempenho";
            using (var g = CreateGraphics()) escala = g.DpiX / 96f;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // LAYERED | TOOLWINDOW (fora do Alt+Tab) | NOACTIVATE | TOPMOST
                cp.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8;
                if (cfg != null && cfg.Travado) cp.ExStyle |= 0x20;  // TRANSPARENT: clique atravessa
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            const uint MODS = 0x2 | 0x4 | 0x4000;  // Ctrl + Shift, sem repetição
            RegisterHotKey(Handle, 1, MODS, (uint)Keys.F9);
            RegisterHotKey(Handle, 2, MODS, (uint)Keys.F10);
            RegisterHotKey(Handle, 3, MODS, (uint)Keys.F11);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            for (int i = 1; i <= 3; i++) UnregisterHotKey(Handle, i);
            base.OnHandleDestroyed(e);
        }

        public void AplicarTravado()
        {
            if (!IsHandleCreated) return;
            int ex = GetWindowLong(Handle, -20);
            ex = cfg.Travado ? ex | 0x20 : ex & ~0x20;
            SetWindowLong(Handle, -20, ex);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x84:  // WM_NCHITTEST: destravado, a janela inteira vira "barra de título" para arrastar
                    if (!cfg.Travado) { m.Result = (IntPtr)2; return; }
                    break;
                case 0x232: // WM_EXITSIZEMOVE
                    cfg.X = Left; cfg.Y = Top; cfg.Canto = Canto.Livre;
                    if (Movido != null) Movido();
                    break;
                case 0xA5:  // WM_NCRBUTTONUP
                    if (MenuDireito != null) MenuDireito.Show(Cursor.Position);
                    return;
                case 0xA3:  // WM_NCLBUTTONDBLCLK
                    if (PedirConfig != null) PedirConfig();
                    return;
                case 0x312: // WM_HOTKEY
                    if (Atalho != null) Atalho(m.WParam.ToInt32());
                    return;
            }
            base.WndProc(ref m);
        }

        // ------------------------------------------------------------ desenho

        int S(float v) { return (int)Math.Round(v * escala); }

        void PrepararFontes()
        {
            float tam = Math.Max(6, Math.Min(40, cfg.TamanhoFonte));
            string chave = cfg.FonteNome + "|" + tam;
            if (chave == fonteChave) return;
            if (fonte != null) { fonte.Dispose(); fontePeq.Dispose(); }
            try { fonte = new Font(cfg.FonteNome, tam, FontStyle.Regular, GraphicsUnit.Point); }
            catch { fonte = new Font("Segoe UI", tam, FontStyle.Regular, GraphicsUnit.Point); }
            fontePeq = new Font(fonte.FontFamily, tam * 0.72f, FontStyle.Regular, GraphicsUnit.Point);
            fonteChave = chave;
        }

        class Item
        {
            public ModuloCfg M;
            public Sensor S;
            public Rectangle R;
        }

        public void Desenhar()
        {
            if (!IsHandleCreated) return;
            if (!cfg.Visivel)
            {
                if (Visible) Hide();
                return;
            }
            Bitmap bmp;
            lock (hub.Trava) bmp = Renderizar();
            using (bmp)
            {
                AplicarBitmap(bmp, Posicao(bmp.Size));
            }
            if (!Visible) Show();
            if ((DateTime.Now - ultimoTopo).TotalSeconds > 2)
            {
                // alguns programas tomam o topo; reafirma de tempos em tempos
                SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
                ultimoTopo = DateTime.Now;
            }
        }

        Point Posicao(Size tam)
        {
            Rectangle tela;
            if (cfg.Canto == Canto.Livre)
            {
                var p = new Point(Left, Top);
                bool visivel = false;
                foreach (var sc in Screen.AllScreens)
                    if (sc.Bounds.IntersectsWith(new Rectangle(p, tam))) visivel = true;
                if (!visivel) p = new Point(Screen.PrimaryScreen.Bounds.X + 40, Screen.PrimaryScreen.Bounds.Y + 40);
                return p;
            }
            tela = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).Bounds;
            int mg = S(cfg.Margem);
            switch (cfg.Canto)
            {
                case Canto.SupDir: return new Point(tela.Right - tam.Width - mg, tela.Top + mg);
                case Canto.InfEsq: return new Point(tela.Left + mg, tela.Bottom - tam.Height - mg);
                case Canto.InfDir: return new Point(tela.Right - tam.Width - mg, tela.Bottom - tam.Height - mg);
                case Canto.Topo: return new Point(tela.Left + (tela.Width - tam.Width) / 2, tela.Top + mg);
                default: return new Point(tela.Left + mg, tela.Top + mg);
            }
        }

        Bitmap Renderizar()
        {
            PrepararFontes();
            int pad = S(7), gap = S(3);
            var itens = new List<Item>();
            foreach (var m in cfg.Modulos) itens.Add(new Item { M = m, S = hub.Achar(m.SensorId) });

            int w, h;
            using (var medir = Medidor())
            using (var g = Graphics.FromImage(medir))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                int linha = (int)Math.Ceiling(fonte.GetHeight(g)) + S(1);
                int alturaG = S(Math.Max(12, cfg.AlturaGrafico));

                if (itens.Count == 0)
                {
                    var t = g.MeasureString("Nenhum módulo — Ctrl+Shift+F9 abre as configurações", fontePeq);
                    w = (int)t.Width + pad * 2; h = (int)t.Height + pad * 2;
                }
                else if (cfg.Disposicao == Disposicao.Vertical)
                {
                    w = S(Math.Max(120, cfg.Largura));
                    int y = pad;
                    foreach (var it in itens)
                    {
                        int hh = it.M.Modo == Modo.Grafico ? linha + alturaG + S(2) : linha;
                        it.R = new Rectangle(pad, y, w - pad * 2, hh);
                        y += hh + gap;
                    }
                    h = y - gap + pad;
                }
                else
                {
                    int x = pad;
                    int hh = linha;
                    foreach (var it in itens) if (it.M.Modo == Modo.Grafico) hh = linha + alturaG + S(2);
                    foreach (var it in itens)
                    {
                        int cw;
                        if (it.M.Modo == Modo.Numero)
                        {
                            string val, un; Textos(it, out val, out un);
                            cw = (int)(Medir(g, it.M.Rotulo + "  ", fonte) + Medir(g, val, fonte) + Medir(g, " " + un, fontePeq)) + S(4);
                        }
                        else cw = S(Math.Max(60, cfg.LarguraCelula));
                        it.R = new Rectangle(x, pad, cw, hh);
                        x += cw + S(14);
                    }
                    w = x - S(14) + pad;
                    h = hh + pad * 2;
                }
            }

            var bmp = new Bitmap(Math.Max(w, 1), Math.Max(h, 1), PixelFormat.Format32bppArgb);
            bmp.SetResolution(96 * escala, 96 * escala);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                int alfa = Math.Max(0, Math.Min(100, cfg.OpacidadeFundo)) * 255 / 100;
                if (!cfg.Travado) alfa = Math.Max(alfa, 90);  // destravado precisa de fundo para o mouse "pegar"
                if (alfa > 0)
                    using (var caminho = Arredondado(new Rectangle(0, 0, w - 1, h - 1), S(6)))
                    using (var b = new SolidBrush(Color.FromArgb(alfa, cfg.CorFundo)))
                        g.FillPath(b, caminho);
                if (!cfg.Travado)
                    using (var caminho = Arredondado(new Rectangle(0, 0, w - 1, h - 1), S(6)))
                    using (var p = new Pen(Color.FromArgb(230, 255, 200, 0), S(1.5f)) { DashStyle = DashStyle.Dash })
                        g.DrawPath(p, caminho);

                if (itens.Count == 0)
                    Escrever(g, "Nenhum módulo — Ctrl+Shift+F9 abre as configurações", fontePeq, Color.Gainsboro, pad, pad);

                foreach (var it in itens) DesenharItem(g, it);
            }
            return bmp;
        }

        Bitmap Medidor()
        {
            var b = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
            b.SetResolution(96 * escala, 96 * escala);
            return b;
        }

        void Textos(Item it, out string val, out string un)
        {
            val = it.S == null ? "n/d" : it.S.Formatar(it.M.Casas);
            un = !string.IsNullOrEmpty(it.M.Unidade) ? it.M.Unidade : (it.S == null ? "" : it.S.Unidade);
            if (it.S != null && (it.S.Texto != null || !it.S.Valido)) un = "";
        }

        public static bool EmAlerta(ModuloCfg m, Sensor s)
        {
            return m.Alerta > 0 && s != null && s.Valido && s.Texto == null && s.Valor >= m.Alerta;
        }

        void DesenharItem(Graphics g, Item it)
        {
            string val, un;
            Textos(it, out val, out un);
            Color corVal = EmAlerta(it.M, it.S) ? Color.FromArgb(255, 90, 90) : cfg.CorValor;
            Color corUn = Color.FromArgb(200, 180, 186, 196);
            var r = it.R;
            int linha = (int)Math.Ceiling(fonte.GetHeight(g)) + S(1);
            float yPeq = r.Y + (fonte.GetHeight(g) - fontePeq.GetHeight(g)) * 0.78f;

            float wUn = un.Length > 0 ? Medir(g, " " + un, fontePeq) : 0;
            float wVal = Medir(g, val, fonte);

            if (it.M.Modo == Modo.Mini)
            {
                float colRot = Math.Max(Medir(g, it.M.Rotulo, fonte) + S(6), r.Width * 0.30f);
                float colVal = Math.Max(wVal + wUn + S(6), r.Width * 0.30f);
                Escrever(g, it.M.Rotulo, fonte, it.M.Cor, r.X, r.Y);
                var rg = new RectangleF(r.X + colRot, r.Y + S(2), r.Width - colRot - colVal, linha - S(4));
                if (rg.Width > S(10)) Grafico(g, rg, it);
                Escrever(g, val, fonte, corVal, r.Right - wUn - wVal, r.Y);
                if (wUn > 0) Escrever(g, " " + un, fontePeq, corUn, r.Right - wUn, yPeq);
                return;
            }

            // linha de texto: rótulo à esquerda, valor + unidade à direita
            Escrever(g, it.M.Rotulo, fonte, it.M.Cor, r.X, r.Y);
            Escrever(g, val, fonte, corVal, r.Right - wUn - wVal, r.Y);
            if (wUn > 0) Escrever(g, " " + un, fontePeq, corUn, r.Right - wUn, yPeq);

            if (it.M.Modo == Modo.Grafico)
            {
                var rg = new RectangleF(r.X, r.Y + linha, r.Width, r.Height - linha - S(2));
                Grafico(g, rg, it);
            }
        }

        void Grafico(Graphics g, RectangleF rg, Item it)
        {
            using (var fundo = new SolidBrush(Color.FromArgb(38, 255, 255, 255)))
                g.FillRectangle(fundo, rg);
            using (var grade = new Pen(Color.FromArgb(28, 255, 255, 255), 1))
                g.DrawLine(grade, rg.Left, rg.Top + rg.Height / 2, rg.Right, rg.Top + rg.Height / 2);

            var s = it.S;
            if (s == null || s.Qtd == 0) return;

            float passo = S(2);
            int n = Math.Min(s.Qtd, (int)(rg.Width / passo) + 1);
            double min = it.M.Min, max = it.M.Max;
            if (max <= min)
            {
                if (s.MaxPadrao > 0 && min < s.MaxPadrao) max = s.MaxPadrao;
                else
                {
                    max = min;
                    for (int k = 0; k < n; k++) { double v = s.Amostra(k); if (!double.IsNaN(v) && v > max) max = v; }
                    max = max <= min ? min + 1 : min + (max - min) * 1.15;
                }
            }

            var pontos = new List<PointF>();
            Action fechar = () =>
            {
                if (pontos.Count >= 2)
                {
                    var area = new List<PointF>(pontos);
                    area.Add(new PointF(pontos[pontos.Count - 1].X, rg.Bottom));
                    area.Add(new PointF(pontos[0].X, rg.Bottom));
                    using (var b = new SolidBrush(Color.FromArgb(70, it.M.Cor)))
                        g.FillPolygon(b, area.ToArray());
                    using (var p = new Pen(it.M.Cor, S(1.4f)))
                        g.DrawLines(p, pontos.ToArray());
                }
                pontos.Clear();
            };
            for (int k = n - 1; k >= 0; k--)
            {
                double v = s.Amostra(k);
                if (double.IsNaN(v)) { fechar(); continue; }
                double f = (v - min) / (max - min);
                f = Math.Max(0, Math.Min(1, f));
                pontos.Add(new PointF(rg.Right - k * passo, (float)(rg.Bottom - f * (rg.Height - 1))));
            }
            fechar();
        }

        static readonly StringFormat formato = CriarFormato();
        static StringFormat CriarFormato()
        {
            var f = (StringFormat)StringFormat.GenericTypographic.Clone();
            f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return f;
        }

        static float Medir(Graphics g, string t, Font f)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            return g.MeasureString(t, f, PointF.Empty, formato).Width;
        }

        void Escrever(Graphics g, string t, Font f, Color c, float x, float y)
        {
            if (string.IsNullOrEmpty(t)) return;
            if (cfg.Contorno)
                using (var sombra = new SolidBrush(Color.FromArgb(200, 0, 0, 0)))
                {
                    float d = Math.Max(1, escala);
                    g.DrawString(t, f, sombra, x + d, y + d, formato);
                    g.DrawString(t, f, sombra, x - d * 0.5f, y, formato);
                    g.DrawString(t, f, sombra, x, y - d * 0.5f, formato);
                }
            using (var b = new SolidBrush(c)) g.DrawString(t, f, b, x, y, formato);
        }

        static GraphicsPath Arredondado(Rectangle r, int raio)
        {
            var p = new GraphicsPath();
            int d = raio * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ------------------------------------------------------------ Win32

        void AplicarBitmap(Bitmap bmp, Point pos)
        {
            IntPtr telaDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(telaDc);
            IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr antigo = SelectObject(memDc, hBmp);
            try
            {
                var tam = new SIZE { cx = bmp.Width, cy = bmp.Height };
                var origem = new POINT();
                var destino = new POINT { x = pos.X, y = pos.Y };
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindow(Handle, telaDc, ref destino, ref tam, memDc, ref origem, 0, ref blend, 2);
            }
            finally
            {
                SelectObject(memDc, antigo);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, telaDc);
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pDst, ref SIZE sz, IntPtr src, ref POINT pSrc, int key, ref BLENDFUNCTION b, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr depois, int x, int y, int cx, int cy, uint f);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    }
}
