using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorDesempenho
{
    public class Configuracoes : Form
    {
        readonly AppCfg cfg;
        readonly Hub hub;
        readonly Action aplicar;

        readonly TreeView arvore = new TreeView();
        readonly TextBox busca = new TextBox();
        readonly ListBox lista = new ListBox();
        readonly PropertyGrid pgMod = new PropertyGrid();
        readonly PropertyGrid pgGeral = new PropertyGrid();
        int versaoArvore = -1;
        float esc = 1;

        public static readonly Color[] Paleta =
        {
            Color.FromArgb(0x4F, 0xC3, 0xF7), Color.FromArgb(0x76, 0xFF, 0x03), Color.FromArgb(0xFF, 0xB7, 0x4D),
            Color.FromArgb(0xCE, 0x93, 0xD8), Color.FromArgb(0xFF, 0xEB, 0x3B), Color.FromArgb(0xFF, 0x80, 0xAB),
            Color.FromArgb(0x80, 0xCB, 0xC4), Color.FromArgb(0xB0, 0xBE, 0xC5)
        };

        int D(int v) { return (int)(v * esc); }

        public Configuracoes(AppCfg c, Hub h, Action aplicar)
        {
            cfg = c; hub = h; this.aplicar = aplicar;
            using (var g = CreateGraphics()) esc = g.DpiX / 96f;
            Text = "Monitor de desempenho — configurações";
            Font = new Font("Segoe UI", 9f);
            Size = new Size(D(1060), D(680));
            MinimumSize = new Size(D(760), D(480));
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Icone.Criar();

            var abas = new TabControl { Dock = DockStyle.Fill };
            var abaMod = new TabPage("Módulos");
            var abaGeral = new TabPage("Geral");
            abas.TabPages.Add(abaMod);
            abas.TabPages.Add(abaGeral);

            // ---------------- sensores disponíveis (esquerda)
            var divisao = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
            var titSens = new Label
            {
                Text = "Sensores disponíveis — duplo clique adiciona ao overlay",
                Dock = DockStyle.Top, Height = D(24), TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold)
            };
            busca.Dock = DockStyle.Top;
            busca.TextChanged += (s, e) => ConstruirArvore();
            arvore.Dock = DockStyle.Fill;
            arvore.HideSelection = false;
            arvore.NodeMouseDoubleClick += (s, e) => { if (e.Node.Tag is string) Adicionar((string)e.Node.Tag); };
            divisao.Panel1.Controls.Add(arvore);
            divisao.Panel1.Controls.Add(busca);
            divisao.Panel1.Controls.Add(titSens);
            divisao.Panel1.Padding = new Padding(D(4));

            // ---------------- módulos do overlay (direita)
            var titMod = new Label
            {
                Text = "Módulos no overlay (de cima para baixo)",
                Dock = DockStyle.Top, Height = D(24), TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold)
            };
            var botoes = new FlowLayoutPanel { Dock = DockStyle.Top, Height = D(34), WrapContents = false };
            botoes.Controls.Add(Botao("Adicionar selecionado", (s, e) =>
            {
                if (arvore.SelectedNode != null && arvore.SelectedNode.Tag is string) Adicionar((string)arvore.SelectedNode.Tag);
            }));
            botoes.Controls.Add(Botao("▲ Subir", (s, e) => Mover(-1)));
            botoes.Controls.Add(Botao("▼ Descer", (s, e) => Mover(1)));
            botoes.Controls.Add(Botao("Duplicar", (s, e) => Duplicar()));
            botoes.Controls.Add(Botao("Remover", (s, e) => Remover()));

            var divDir = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
            lista.Dock = DockStyle.Fill;
            lista.IntegralHeight = false;
            lista.DrawMode = DrawMode.OwnerDrawFixed;
            lista.ItemHeight = D(22);
            lista.DrawItem += DesenharItemLista;
            lista.SelectedIndexChanged += (s, e) => SelecionarModulo();
            lista.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) Remover(); };
            pgMod.Dock = DockStyle.Fill;
            pgMod.ToolbarVisible = false;
            pgMod.HelpVisible = true;
            pgMod.PropertyValueChanged += (s, e) => { lista.Invalidate(); aplicar(); };
            divDir.Panel1.Controls.Add(lista);
            divDir.Panel2.Controls.Add(pgMod);

            divisao.Panel2.Controls.Add(divDir);
            divisao.Panel2.Controls.Add(botoes);
            divisao.Panel2.Controls.Add(titMod);
            divisao.Panel2.Padding = new Padding(D(4));
            abaMod.Controls.Add(divisao);

            // ---------------- geral
            var dica = new Label
            {
                Dock = DockStyle.Top, Height = D(64), Padding = new Padding(D(6)),
                Text = "Atalhos: Ctrl+Shift+F9 abre esta janela · Ctrl+Shift+F10 mostra/esconde o overlay · " +
                       "Ctrl+Shift+F11 destrava para arrastar (trava de novo com o mesmo atalho).\r\n" +
                       "O overlay fica por cima de janelas e jogos em modo janela/tela cheia sem bordas. Para jogos em tela cheia exclusiva, " +
                       "ligue \"Mostrar dentro do jogo (RTSS)\" com o RivaTuner aberto."
            };
            pgGeral.Dock = DockStyle.Fill;
            pgGeral.ToolbarVisible = false;
            pgGeral.SelectedObject = cfg;
            pgGeral.PropertyValueChanged += (s, e) => aplicar();
            abaGeral.Controls.Add(pgGeral);
            abaGeral.Controls.Add(dica);

            // ---------------- rodapé
            var rodape = new Panel { Dock = DockStyle.Bottom, Height = D(40) };
            var fechar = new Button { Text = "Salvar e fechar", Width = D(130), Height = D(28), Anchor = AnchorStyles.Right | AnchorStyles.Top };
            fechar.Location = new Point(rodape.Width - fechar.Width - D(10), D(6));
            fechar.Click += (s, e) => Close();
            var obs = new Label
            {
                AutoSize = true, Location = new Point(D(10), D(12)), ForeColor = Color.DimGray,
                Text = "As mudanças aparecem na hora. Salvo em config.xml ao lado do programa."
            };
            rodape.Controls.Add(fechar);
            rodape.Controls.Add(obs);

            Controls.Add(abas);
            Controls.Add(rodape);

            Shown += (s, e) =>
            {
                divisao.SplitterDistance = (int)(divisao.Width * 0.46);
                divDir.SplitterDistance = (int)(divDir.Height * 0.42);
                SendMessage(busca.Handle, 0x1501, (IntPtr)1, "Buscar sensor (ex.: temp, gpu, package, fps)");
            };
            FormClosed += (s, e) => cfg.Salvar();

            ConstruirArvore();
            RecarregarLista(0);
        }

        Button Botao(string t, EventHandler clique)
        {
            var b = new Button { Text = t, AutoSize = true, Height = D(28) };
            b.Click += clique;
            return b;
        }

        // ---------------------------------------------------------------- árvore de sensores

        string TextoNo(Sensor s)
        {
            string v = s.Formatar(-1);
            return s.Nome + "    " + v + (s.Texto == null && s.Valido ? " " + s.Unidade : "");
        }

        void ConstruirArvore()
        {
            string filtro = busca.Text.Trim().ToLowerInvariant();
            arvore.BeginUpdate();
            arvore.Nodes.Clear();
            lock (hub.Trava)
            {
                foreach (var f in hub.Fontes)
                {
                    var nf = new TreeNode(f.Nome + (f.Ativa ? "" : "   (indisponível: " + f.Dica + ")"));
                    var grupos = new Dictionary<string, TreeNode>();
                    foreach (var s in f.Sensores)
                    {
                        if (filtro.Length > 0 && !(s.Nome + " " + s.Grupo + " " + s.Unidade).ToLowerInvariant().Contains(filtro)) continue;
                        TreeNode ng;
                        if (!grupos.TryGetValue(s.Grupo, out ng))
                        {
                            ng = new TreeNode(s.Grupo);
                            grupos[s.Grupo] = ng;
                            nf.Nodes.Add(ng);
                        }
                        ng.Nodes.Add(new TreeNode(TextoNo(s)) { Tag = s.Id });
                    }
                    if (nf.Nodes.Count == 0 && filtro.Length > 0) continue;
                    arvore.Nodes.Add(nf);
                    nf.Expand();
                    if (filtro.Length > 0 || f is FonteWindows || f is FonteNvidia || f is FonteRtss)
                        foreach (TreeNode ng in nf.Nodes) ng.Expand();
                }
                versaoArvore = hub.Versao;
            }
            if (arvore.Nodes.Count > 0) arvore.Nodes[0].EnsureVisible();
            arvore.EndUpdate();
        }

        // chamado a cada atualização dos sensores
        public void AtualizarValores()
        {
            if (hub.Versao != versaoArvore) { ConstruirArvore(); return; }
            lock (hub.Trava)
            {
                foreach (TreeNode nf in arvore.Nodes)
                    foreach (TreeNode ng in nf.Nodes)
                    {
                        if (!ng.IsExpanded) continue;
                        foreach (TreeNode n in ng.Nodes)
                        {
                            var s = hub.Achar(n.Tag as string);
                            if (s == null) continue;
                            string t = TextoNo(s);
                            if (n.Text != t) n.Text = t;
                        }
                    }
            }
            lista.Invalidate();
        }

        // ---------------------------------------------------------------- lista de módulos

        void DesenharItemLista(object o, DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= cfg.Modulos.Count) return;
            var m = cfg.Modulos[e.Index];
            var r = e.Bounds;
            using (var b = new SolidBrush(m.Cor)) e.Graphics.FillRectangle(b, r.X + D(4), r.Y + D(5), D(10), r.Height - D(10));
            Sensor s;
            lock (hub.Trava) s = hub.Achar(m.SensorId);
            string valor = s == null ? "sensor não encontrado" : s.Formatar(m.Casas) + (s.Texto == null && s.Valido ? " " + s.Unidade : "");
            TextRenderer.DrawText(e.Graphics, m.ToString(), e.Font, new Point(r.X + D(20), r.Y + D(3)), e.ForeColor);
            TextRenderer.DrawText(e.Graphics, valor, e.Font, new Rectangle(r.X, r.Y, r.Width - D(6), r.Height), e.ForeColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            e.DrawFocusRectangle();
        }

        void RecarregarLista(int selecionar)
        {
            lista.BeginUpdate();
            lista.Items.Clear();
            foreach (var m in cfg.Modulos) lista.Items.Add(m);
            lista.EndUpdate();
            if (lista.Items.Count > 0) lista.SelectedIndex = Math.Max(0, Math.Min(selecionar, lista.Items.Count - 1));
            else pgMod.SelectedObject = null;
        }

        void SelecionarModulo()
        {
            int i = lista.SelectedIndex;
            if (i < 0 || i >= cfg.Modulos.Count) { pgMod.SelectedObject = null; return; }
            var m = cfg.Modulos[i];
            lock (hub.Trava)
            {
                var s = hub.Achar(m.SensorId);
                m.SensorNome = s == null ? m.SensorId + " (não encontrado agora)" : s.Fonte + " › " + s.Grupo + " › " + s.Nome;
            }
            pgMod.SelectedObject = m;
        }

        public static ModuloCfg NovoModulo(Sensor s, int indice)
        {
            var m = new ModuloCfg();
            m.SensorId = s.Id;
            m.Rotulo = s.Nome;
            m.Cor = Paleta[indice % Paleta.Length];
            return m;
        }

        void Adicionar(string id)
        {
            Sensor s;
            lock (hub.Trava) s = hub.Achar(id);
            if (s == null) return;
            cfg.Modulos.Add(NovoModulo(s, cfg.Modulos.Count));
            RecarregarLista(cfg.Modulos.Count - 1);
            aplicar();
        }

        void Mover(int d)
        {
            int i = lista.SelectedIndex, j = i + d;
            if (i < 0 || j < 0 || j >= cfg.Modulos.Count) return;
            var m = cfg.Modulos[i];
            cfg.Modulos.RemoveAt(i);
            cfg.Modulos.Insert(j, m);
            RecarregarLista(j);
            aplicar();
        }

        void Duplicar()
        {
            int i = lista.SelectedIndex;
            if (i < 0) return;
            var o = cfg.Modulos[i];
            var m = new ModuloCfg
            {
                SensorId = o.SensorId, Rotulo = o.Rotulo, Modo = o.Modo, Cor = o.Cor, Casas = o.Casas,
                Unidade = o.Unidade, Alerta = o.Alerta, Min = o.Min, Max = o.Max
            };
            cfg.Modulos.Insert(i + 1, m);
            RecarregarLista(i + 1);
            aplicar();
        }

        void Remover()
        {
            int i = lista.SelectedIndex;
            if (i < 0) return;
            cfg.Modulos.RemoveAt(i);
            RecarregarLista(i);
            aplicar();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    }
}
