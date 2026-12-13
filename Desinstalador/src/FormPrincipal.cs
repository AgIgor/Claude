using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Desinstalador
{
    class FormPrincipal : Form
    {
        readonly TextBox busca;
        readonly ListView lista;
        readonly ImageList icones;
        readonly Label detalhes, status;
        readonly Button btnDesinstalar, btnForcar;
        List<ProgramaInstalado> todos = new List<ProgramaInstalado>();
        readonly Dictionary<string, string> chaveIcone = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int colOrdem;
        bool crescente = true;

        public FormPrincipal()
        {
            Text = "Desinstalador";
            Font = new Font("Segoe UI", 9.75f);
            ClientSize = new Size(Util.E(1040), Util.E(680));
            MinimumSize = new Size(Util.E(760), Util.E(480));
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // topo
            var topo = new Panel { Dock = DockStyle.Top, Height = Util.E(56), BackColor = Color.FromArgb(32, 36, 44) };
            var titulo = new Label { Text = "Desinstalador", ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 14f), AutoSize = true, Location = new Point(Util.E(14), Util.E(13)) };
            busca = new TextBox { Location = new Point(Util.E(200), Util.E(16)), Width = Util.E(420), Anchor = AnchorStyles.Left | AnchorStyles.Top };
            SetCue(busca, "Buscar por nome ou editor...");
            var atualizar = new Button { Text = "Atualizar lista", Location = new Point(Util.E(632), Util.E(13)), Size = new Size(Util.E(120), Util.E(30)), BackColor = Color.FromArgb(58, 64, 76), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            atualizar.FlatAppearance.BorderSize = 0;
            var backups = new Button { Text = "Backups", Location = new Point(Util.E(760), Util.E(13)), Size = new Size(Util.E(90), Util.E(30)), BackColor = Color.FromArgb(58, 64, 76), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            backups.FlatAppearance.BorderSize = 0;
            topo.Controls.AddRange(new Control[] { titulo, busca, atualizar, backups });

            // lista
            int tam = Util.E(20);
            icones = new ImageList { ImageSize = new Size(tam, tam), ColorDepth = ColorDepth.Depth32Bit };
            icones.Images.Add("_", SystemIcons.Application.ToBitmap());
            lista = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                SmallImageList = icones,
                BorderStyle = BorderStyle.None
            };
            lista.Columns.Add("Programa", Util.E(380));
            lista.Columns.Add("Editor", Util.E(220));
            lista.Columns.Add("Versão", Util.E(120));
            lista.Columns.Add("Tamanho", Util.E(90), HorizontalAlignment.Right);
            lista.Columns.Add("Instalado em", Util.E(100));
            lista.Columns.Add("Tipo", Util.E(80));

            // rodapé
            var baixo = new Panel { Dock = DockStyle.Bottom, Height = Util.E(112), Padding = new Padding(Util.E(10), Util.E(8), Util.E(10), Util.E(6)) };
            detalhes = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, ForeColor = Color.FromArgb(70, 70, 70), UseMnemonic = false };
            status = new Label { Dock = DockStyle.Bottom, Height = Util.E(22), ForeColor = Color.Gray };
            var botoes = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Util.E(250), FlowDirection = FlowDirection.TopDown };
            btnDesinstalar = new Button { Text = "Desinstalar", Size = new Size(Util.E(236), Util.E(38)), BackColor = Color.FromArgb(196, 43, 28), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 10.5f) };
            btnDesinstalar.FlatAppearance.BorderSize = 0;
            btnForcar = new Button { Text = "Só procurar restos / remover à força", Size = new Size(Util.E(236), Util.E(32)) };
            botoes.Controls.Add(btnDesinstalar);
            botoes.Controls.Add(btnForcar);
            baixo.Controls.Add(detalhes);
            baixo.Controls.Add(botoes);
            baixo.Controls.Add(status);

            Controls.Add(lista);
            Controls.Add(topo);
            Controls.Add(baixo);

            var menu = new ContextMenuStrip();
            menu.Items.Add("Desinstalar", null, (s, e) => Desinstalar(false));
            menu.Items.Add("Só procurar restos / remover à força", null, (s, e) => Desinstalar(true));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Abrir pasta de instalação", null, (s, e) => { var p = Selecionado(); if (p != null && p.PastaInstalacao != null) Util.AbrirNoExplorer(Util.LimparCaminho(p.PastaInstalacao)); });
            menu.Items.Add("Abrir no Editor do Registro", null, (s, e) => { var p = Selecionado(); if (p != null) Util.AbrirNoRegedit(p.ChaveCompleta); });
            menu.Items.Add("Copiar comando de desinstalação", null, (s, e) => { var p = Selecionado(); if (p != null) Clipboard.SetText(p.ComandoDesinstalar); });
            menu.Items.Add("Pesquisar na internet", null, (s, e) => { var p = Selecionado(); if (p != null) try { Process.Start("https://www.bing.com/search?q=" + Uri.EscapeDataString(p.Nome)); } catch { } });
            lista.ContextMenuStrip = menu;

            busca.TextChanged += (s, e) => Preencher();
            atualizar.Click += (s, e) => Recarregar();
            backups.Click += (s, e) => { string d = Path.Combine(Util.PastaDados, "Backups"); Directory.CreateDirectory(d); Util.AbrirNoExplorer(d); };
            lista.SelectedIndexChanged += (s, e) => MostrarDetalhes();
            lista.DoubleClick += (s, e) => Desinstalar(false);
            lista.ColumnClick += Ordenar;
            lista.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) Desinstalar(false); };
            btnDesinstalar.Click += (s, e) => Desinstalar(false);
            btnForcar.Click += (s, e) => Desinstalar(true);
            Shown += (s, e) => { Recarregar(); busca.Focus(); };
            MostrarDetalhes();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        static void SetCue(TextBox t, string texto)
        {
            t.HandleCreated += (s, e) => SendMessage(t.Handle, 0x1501, (IntPtr)1, texto);
        }

        ProgramaInstalado Selecionado()
        {
            return lista.SelectedItems.Count == 0 ? null : (ProgramaInstalado)lista.SelectedItems[0].Tag;
        }

        void Recarregar()
        {
            Cursor = Cursors.WaitCursor;
            try { todos = ListaProgramas.Carregar(); }
            finally { Cursor = Cursors.Default; }
            Preencher();
            CarregarIcones();
        }

        void Preencher()
        {
            string f = busca.Text.Trim();
            var sel = Selecionado();
            lista.BeginUpdate();
            lista.ListViewItemSorter = null;
            lista.Items.Clear();
            foreach (var p in todos)
            {
                if (f.Length > 0 && p.Nome.IndexOf(f, StringComparison.CurrentCultureIgnoreCase) < 0 && p.Editor.IndexOf(f, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                string ic;
                var it = new ListViewItem(new[] {
                    p.Nome, p.Editor, p.Versao, Util.TamanhoTexto(p.TamanhoKB),
                    p.Data.HasValue ? p.Data.Value.ToString("dd/MM/yyyy") : "", p.Origem })
                {
                    Tag = p,
                    ImageKey = p.Icone != null && chaveIcone.TryGetValue(p.Icone, out ic) ? ic : "_"
                };
                lista.Items.Add(it);
                if (sel != null && sel.CaminhoChave == p.CaminhoChave) it.Selected = true;
            }
            lista.ListViewItemSorter = new Comparador(colOrdem, crescente);
            lista.EndUpdate();
            long total = todos.Sum(p => p.TamanhoKB);
            status.Text = lista.Items.Count + " de " + todos.Count + " programas  ·  " + Util.TamanhoTexto(total) + " informados pelos instaladores";
            MostrarDetalhes();
        }

        async void CarregarIcones()
        {
            var faltam = todos.Where(p => p.Icone != null && !chaveIcone.ContainsKey(p.Icone)).Select(p => p.Icone).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (faltam.Count == 0) return;
            var r = await Task.Run(() => faltam.Select(c => new { C = c, B = Util.Icone(c) }).ToList());
            foreach (var x in r)
            {
                if (x.B == null) { chaveIcone[x.C] = "_"; continue; }
                string k = "i" + chaveIcone.Count;
                icones.Images.Add(k, x.B);
                chaveIcone[x.C] = k;
            }
            lista.BeginUpdate();
            foreach (ListViewItem it in lista.Items)
            {
                var p = (ProgramaInstalado)it.Tag;
                string ic;
                if (p.Icone != null && chaveIcone.TryGetValue(p.Icone, out ic)) it.ImageKey = ic;
            }
            lista.EndUpdate();
        }

        void MostrarDetalhes()
        {
            var p = Selecionado();
            btnDesinstalar.Enabled = btnForcar.Enabled = p != null;
            if (p == null) { detalhes.Text = "Escolha um programa na lista.\nO Desinstalador roda o desinstalador do próprio programa e depois procura pastas, registros, atalhos, serviços e tarefas que ficaram para trás."; return; }
            detalhes.Text =
                p.Nome + (p.Versao.Length > 0 ? "  " + p.Versao : "") + "\n" +
                "Pasta: " + (p.PastaInstalacao ?? "(não informada)") + "\n" +
                "Desinstalador: " + (p.EhMsi ? "Windows Installer " + p.CodigoMsi : p.ComandoDesinstalar) + "\n" +
                "Registro: " + p.ChaveCompleta;
        }

        void Ordenar(object sender, ColumnClickEventArgs e)
        {
            if (e.Column == colOrdem) crescente = !crescente;
            else { colOrdem = e.Column; crescente = e.Column != 3; }
            lista.ListViewItemSorter = new Comparador(colOrdem, crescente);
        }

        class Comparador : IComparer
        {
            readonly int col; readonly bool cresc;
            public Comparador(int col, bool cresc) { this.col = col; this.cresc = cresc; }
            public int Compare(object x, object y)
            {
                var a = (ProgramaInstalado)((ListViewItem)x).Tag;
                var b = (ProgramaInstalado)((ListViewItem)y).Tag;
                int r;
                switch (col)
                {
                    case 1: r = string.Compare(a.Editor, b.Editor, StringComparison.CurrentCultureIgnoreCase); break;
                    case 2: r = string.Compare(a.Versao, b.Versao, StringComparison.OrdinalIgnoreCase); break;
                    case 3: r = a.TamanhoKB.CompareTo(b.TamanhoKB); break;
                    case 4: r = Nullable.Compare(a.Data, b.Data); break;
                    case 5: r = string.Compare(a.Origem, b.Origem, StringComparison.Ordinal); break;
                    default: r = 0; break;
                }
                if (r == 0) r = string.Compare(a.Nome, b.Nome, StringComparison.CurrentCultureIgnoreCase);
                return cresc ? r : -r;
            }
        }

        async void Desinstalar(bool forcar)
        {
            var p = Selecionado();
            if (p == null) return;
            var outros = todos.Where(o => o != p).ToList();
            bool chaveSegura = true;

            if (forcar)
            {
                if (MessageBox.Show(this,
                    "Procurar e remover os restos de \"" + p.Nome + "\" sem rodar o desinstalador dele?\n\n" +
                    "Use quando o programa já foi desinstalado mas deixou coisas para trás, ou quando o desinstalador está quebrado.\n" +
                    "Nada é apagado sem você revisar a lista antes.",
                    "Remover à força", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            else
            {
                if (MessageBox.Show(this,
                    "Desinstalar \"" + p.Nome + "\"?\n\n" +
                    "1. O desinstalador do próprio programa será aberto.\n" +
                    "2. Quando ele terminar, o Desinstalador procura pastas, registros, atalhos, serviços e tarefas que ficaram.\n" +
                    "3. Você revisa a lista e escolhe o que apagar (com backup do registro).",
                    "Desinstalar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                DialogResult r;
                using (var f = new FormAguarde(p)) r = f.ShowDialog(this);
                if (r == DialogResult.Cancel) { Recarregar(); return; }
                if (r == DialogResult.OK && p.ChaveAindaExiste())
                {
                    if (MessageBox.Show(this,
                        "\"" + p.Nome + "\" ainda aparece como instalado — a desinstalação pode ter sido cancelada ou falhado.\n\n" +
                        "Procurar restos mesmo assim? (Tudo o que for encontrado vai aparecer para você decidir.)",
                        "Desinstalador", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { Recarregar(); return; }
                    chaveSegura = false;
                }
            }

            await ProcurarRestos(p, outros, chaveSegura);
            Recarregar();
        }

        async Task ProcurarRestos(ProgramaInstalado p, List<ProgramaInstalado> outros, bool chaveSegura)
        {
            status.Text = "Procurando restos de " + p.Nome + "...";
            Enabled = false;
            UseWaitCursor = true;
            List<Resto> restos;
            List<string> avisos;
            try
            {
                var v = new Varredura(p, outros, chaveSegura);
                restos = await Util.EmSta(() => v.Executar());
                avisos = v.Avisos;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Erro ao procurar restos: " + ex.Message, "Desinstalador", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                UseWaitCursor = false;
                Enabled = true;
            }
            if (restos.Count == 0)
            {
                MessageBox.Show(this, "Nenhum resto de \"" + p.Nome + "\" foi encontrado. Está tudo limpo." +
                    (avisos.Count > 0 ? "\n\n" + string.Join("\n", avisos.Distinct()) : ""), "Desinstalador", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var f = new FormRestos(p, restos, avisos)) f.ShowDialog(this);
        }
    }
}
