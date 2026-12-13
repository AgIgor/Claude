using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Otimizador
{
    class FormPrincipal : Form
    {
        public static readonly Color CorCritico = Color.FromArgb(196, 43, 28);
        public static readonly Color CorAtencao = Color.FromArgb(214, 120, 0);
        public static readonly Color CorInfo = Color.FromArgb(0, 103, 192);
        public static readonly Color CorOk = Color.FromArgb(16, 124, 16);

        readonly ListView lista;
        readonly RichTextBox detalhe;
        readonly Label resumo, status;
        readonly Button btnAnalisar, btnOtimizar, btnSalvar, btnCorrigir;
        List<Achado> achados = new List<Achado>();
        bool ocupado;

        public static Color Cor(Nivel n)
        {
            switch (n)
            {
                case Nivel.Critico: return CorCritico;
                case Nivel.Atencao: return CorAtencao;
                case Nivel.Info: return CorInfo;
                default: return CorOk;
            }
        }

        static Button Botao(string texto, Color fundo, int largura)
        {
            var b = new Button { Text = texto, Size = new Size(Util.E(largura), Util.E(32)), BackColor = fundo, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(Util.E(6), 0, 0, 0) };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        public FormPrincipal()
        {
            Text = "Otimizador";
            Font = new Font("Segoe UI", 9.75f);
            ClientSize = new Size(Util.E(1080), Util.E(720));
            MinimumSize = new Size(Util.E(800), Util.E(520));
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // topo
            var topo = new Panel { Dock = DockStyle.Top, Height = Util.E(58), BackColor = Color.FromArgb(32, 36, 44) };
            var titulo = new Label { Text = "Otimizador", ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 14f), AutoSize = true, Location = new Point(Util.E(14), Util.E(14)) };
            var botoes = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Util.E(560), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, Util.E(13), Util.E(10), 0), BackColor = Color.Transparent };
            btnOtimizar = Botao("Otimizar automaticamente", Color.FromArgb(0, 120, 212), 200);
            btnOtimizar.Font = new Font("Segoe UI Semibold", 9.75f);
            btnAnalisar = Botao("Analisar de novo", Color.FromArgb(58, 64, 76), 140);
            btnSalvar = Botao("Salvar relatório", Color.FromArgb(58, 64, 76), 140);
            botoes.Controls.AddRange(new Control[] { btnOtimizar, btnAnalisar, btnSalvar });
            topo.Controls.Add(titulo);
            topo.Controls.Add(botoes);

            resumo = new Label { Dock = DockStyle.Top, Height = Util.E(34), Padding = new Padding(Util.E(14), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI Semibold", 10.5f), BackColor = Color.FromArgb(243, 244, 246) };

            // lista
            var icones = new ImageList { ImageSize = new Size(Util.E(16), Util.E(16)), ColorDepth = ColorDepth.Depth32Bit };
            foreach (Nivel n in Enum.GetValues(typeof(Nivel))) icones.Images.Add(n.ToString(), Bolinha(Cor(n), Util.E(16)));
            lista = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                SmallImageList = icones,
                BorderStyle = BorderStyle.None,
                ShowGroups = true
            };
            lista.Columns.Add("Situação", Util.E(110));
            lista.Columns.Add("Verificação", Util.E(330));
            lista.Columns.Add("Resultado", Util.E(600));

            // detalhe
            var baixo = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Util.E(12), Util.E(8), Util.E(12), Util.E(4)) };
            detalhe = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, DetectUrls = false };
            var lateral = new Panel { Dock = DockStyle.Right, Width = Util.E(250), Padding = new Padding(Util.E(10), 0, 0, 0) };
            btnCorrigir = new Button { Dock = DockStyle.Top, Height = Util.E(40), BackColor = Color.FromArgb(0, 120, 212), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 9.75f), Visible = false };
            btnCorrigir.FlatAppearance.BorderSize = 0;
            lateral.Controls.Add(btnCorrigir);
            baixo.Controls.Add(detalhe);
            baixo.Controls.Add(lateral);

            var divisor = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = Util.E(6), BackColor = Color.FromArgb(225, 228, 232) };
            divisor.Panel1.Controls.Add(lista);
            divisor.Panel2.Controls.Add(baixo);
            divisor.Panel2.BackColor = SystemColors.Window;
            divisor.Panel1.BackColor = SystemColors.Window;

            status = new Label { Dock = DockStyle.Bottom, Height = Util.E(24), ForeColor = Color.Gray, Padding = new Padding(Util.E(10), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };

            Controls.Add(divisor);
            Controls.Add(resumo);
            Controls.Add(topo);
            Controls.Add(status);

            lista.SelectedIndexChanged += (s, e) => MostrarDetalhe();
            btnAnalisar.Click += (s, e) => Analisar();
            btnSalvar.Click += (s, e) => Salvar();
            btnOtimizar.Click += (s, e) => Otimizar();
            btnCorrigir.Click += (s, e) => Corrigir();
            Shown += (s, e) =>
            {
                divisor.SplitterDistance = (int)(divisor.Height * 0.58);
                Analisar();
            };
        }

        static Bitmap Bolinha(Color c, int tam)
        {
            var b = new Bitmap(tam, tam);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int m = Math.Max(2, tam / 6);
                using (var br = new SolidBrush(c)) g.FillEllipse(br, m, m, tam - 2 * m - 1, tam - 2 * m - 1);
            }
            return b;
        }

        void Ocupado(bool sim, string msg)
        {
            ocupado = sim;
            btnAnalisar.Enabled = btnOtimizar.Enabled = btnSalvar.Enabled = btnCorrigir.Enabled = !sim;
            UseWaitCursor = sim;
            if (msg != null) status.Text = msg;
        }

        async void Analisar()
        {
            if (ocupado) return;
            Ocupado(true, "Analisando...");
            resumo.Text = "Analisando o PC, leva alguns segundos...";
            resumo.ForeColor = Color.DimGray;
            Achado selecionado = Selecionado();
            string tituloSel = selecionado == null ? null : selecionado.Titulo;
            try
            {
                achados = await Task.Run(() => new Analisador().Executar(m => BeginInvoke((Action)(() => status.Text = m))));
            }
            catch (Exception ex)
            {
                Ocupado(false, "Erro na análise: " + ex.Message);
                return;
            }
            Preencher(tituloSel);
            Ocupado(false, "Análise concluída às " + DateTime.Now.ToString("HH:mm") + ". Clique em um item para ver o passo a passo.");
        }

        void Preencher(string tituloSel)
        {
            lista.BeginUpdate();
            lista.Items.Clear();
            lista.Groups.Clear();
            foreach (var cat in Analisador.Categorias)
            {
                var itens = achados.Where(a => a.Categoria == cat).ToList();
                if (itens.Count == 0) continue;
                int prob = itens.Count(a => a.Nivel >= Nivel.Atencao);
                var g = new ListViewGroup(cat + (prob > 0 ? "  —  " + prob + " problema(s)" : "  —  tudo certo"));
                lista.Groups.Add(g);
                foreach (var a in itens)
                {
                    var it = new ListViewItem(new[] { Achado.NomeNivel(a.Nivel), a.Titulo, a.Resultado }, a.Nivel.ToString(), g) { Tag = a, UseItemStyleForSubItems = false };
                    it.SubItems[0].ForeColor = Cor(a.Nivel);
                    if (a.Nivel >= Nivel.Atencao) it.SubItems[1].Font = new Font(lista.Font, FontStyle.Bold);
                    lista.Items.Add(it);
                    if (a.Titulo == tituloSel) it.Selected = true;
                }
            }
            lista.EndUpdate();

            int crit = achados.Count(a => a.Nivel == Nivel.Critico), at = achados.Count(a => a.Nivel == Nivel.Atencao);
            resumo.ForeColor = crit > 0 ? CorCritico : at > 0 ? CorAtencao : CorOk;
            resumo.Text = (crit + at == 0 ? "Nenhum problema importante encontrado.   " : "") + Programa.Resumo(achados);
            if (lista.SelectedItems.Count == 0 && lista.Items.Count > 0)
            {
                // seleciona o problema mais grave
                var pior = lista.Items.Cast<ListViewItem>().OrderByDescending(i => ((Achado)i.Tag).Nivel).First();
                pior.Selected = true;
                pior.EnsureVisible();
            }
            MostrarDetalhe();
        }

        Achado Selecionado()
        {
            return lista.SelectedItems.Count == 0 ? null : (Achado)lista.SelectedItems[0].Tag;
        }

        void MostrarDetalhe()
        {
            var a = Selecionado();
            detalhe.Clear();
            btnCorrigir.Visible = a != null && a.Acao != null;
            if (a == null) return;
            if (a.Acao != null) btnCorrigir.Text = (a.Acao.Automatica ? "Corrigir agora: " : "") + a.Acao.Nome;

            Escrever(Achado.NomeNivel(a.Nivel).ToUpperInvariant() + "  ", Cor(a.Nivel), true, 9.75f);
            Escrever(a.Titulo + "\n", Color.Black, true, 11.5f);
            Escrever(a.Resultado + "\n\n", Color.FromArgb(60, 60, 60), false, 9.75f);
            if (a.Detalhe != "") Escrever(a.Detalhe + "\n\n", Color.FromArgb(70, 70, 70), false, 9.75f);
            if (a.Passos.Count > 0)
            {
                Escrever("Passo a passo\n", Color.Black, true, 10.5f);
                for (int i = 0; i < a.Passos.Count; i++)
                    Escrever("  " + (i + 1) + ".  " + a.Passos[i] + "\n", Color.FromArgb(30, 30, 30), false, 9.75f);
            }
            else if (a.Nivel == Nivel.Ok)
                Escrever("Nada a fazer aqui.", CorOk, false, 9.75f);
            detalhe.SelectionStart = 0;
            detalhe.ScrollToCaret();
        }

        void Escrever(string t, Color c, bool negrito, float tam)
        {
            detalhe.SelectionStart = detalhe.TextLength;
            detalhe.SelectionLength = 0;
            detalhe.SelectionColor = c;
            detalhe.SelectionFont = new Font("Segoe UI", tam, negrito ? FontStyle.Bold : FontStyle.Regular);
            detalhe.AppendText(t);
        }

        async void Corrigir()
        {
            var a = Selecionado();
            if (a == null || a.Acao == null || ocupado) return;
            var acao = a.Acao;
            if (acao.Automatica)
            {
                var r = MessageBox.Show(acao.Descricao + "\n\nContinuar?", acao.Nome, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }
            Ocupado(true, acao.Nome + "...");
            var log = new StringBuilder();
            string res;
            try
            {
                res = await Task.Run(() =>
                {
                    string ponto = acao.MudaConfig ? Programa.PontoRestauracao("Otimizador: " + acao.Nome) : null;
                    if (ponto != null) log.AppendLine(ponto);
                    return acao.Executar(m => { lock (log) log.AppendLine(m); });
                });
            }
            catch (Exception ex) { res = "Erro: " + ex.Message; }
            Ocupado(false, acao.Nome + ": " + res);
            if (acao.Automatica)
            {
                string extra = log.ToString().Trim();
                MessageBox.Show(res + (extra != "" ? "\n\n" + (extra.Length > 1500 ? extra.Substring(0, 1500) + "…" : extra) : ""), acao.Nome, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Analisar();
            }
        }

        void Otimizar()
        {
            if (ocupado) return;
            var disp = achados.Where(a => a.Acao != null && a.Acao.Automatica && a.Nivel > Nivel.Ok).ToList();
            if (disp.Count == 0)
            {
                MessageBox.Show("Não há nada para otimizar automaticamente agora.\n\nOs itens restantes (se houver) precisam de uma decisão sua; veja o passo a passo de cada um.", "Otimizador", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var f = new FormOtimizar(disp))
            {
                f.ShowDialog(this);
                if (f.Executou) Analisar();
            }
        }

        void Salvar()
        {
            using (var d = new SaveFileDialog { Filter = "Texto (*.txt)|*.txt", FileName = "Otimizador " + DateTime.Now.ToString("yyyy-MM-dd HHmm") + ".txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop) })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                File.WriteAllText(d.FileName, Programa.Relatorio(achados), new UTF8Encoding(true));
                status.Text = "Relatório salvo em " + d.FileName;
            }
        }
    }
}
