using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Desinstalador
{
    // Lista os restos encontrados para o usuário revisar e escolher o que apagar.
    class FormRestos : Form
    {
        readonly ProgramaInstalado p;
        readonly ListView lista;
        readonly CheckBox chkLixeira;
        readonly Label lblStatus;
        readonly Button btnExcluir;
        static readonly Color CorVerificar = Color.FromArgb(176, 84, 0);

        public FormRestos(ProgramaInstalado p, List<Resto> restos, List<string> avisos)
        {
            this.p = p;
            Text = "Restos de " + p.Nome;
            Font = new Font("Segoe UI", 9.75f);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Util.E(1000), Util.E(600));
            MinimumSize = new Size(Util.E(700), Util.E(400));
            ShowInTaskbar = false;
            ShowIcon = false;

            var topo = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = Util.E(avisos.Count > 0 ? 78 : 46),
                Padding = new Padding(Util.E(10), Util.E(8), Util.E(10), 0),
                Text = "Itens marcados em preto são seguros (já vêm marcados). Os em laranja precisam da sua conferência — dê dois cliques para abrir o local." +
                       (avisos.Count > 0 ? "\n" + string.Join("\n", avisos.Distinct().Take(3)) : "")
            };

            lista = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                ShowItemToolTips = true,
                HideSelection = false
            };
            lista.Columns.Add("Item", Util.E(560));
            lista.Columns.Add("Confiança", Util.E(90));
            lista.Columns.Add("Motivo", Util.E(320));

            var nomesGrupo = new Dictionary<TipoResto, string> {
                { TipoResto.Pasta, "Pastas" }, { TipoResto.Arquivo, "Atalhos e arquivos" },
                { TipoResto.ChaveRegistro, "Chaves do registro" }, { TipoResto.ValorRegistro, "Valores do registro (inicialização etc.)" },
                { TipoResto.Servico, "Serviços" }, { TipoResto.Tarefa, "Tarefas agendadas" }, { TipoResto.RegraFirewall, "Regras do firewall" } };
            var grupos = new Dictionary<TipoResto, ListViewGroup>();
            foreach (var kv in nomesGrupo.OrderBy(k => OrdemGrupo(k.Key)))
            {
                var g = new ListViewGroup(kv.Value);
                grupos[kv.Key] = g;
                lista.Groups.Add(g);
            }
            foreach (var r in restos.OrderBy(r => OrdemGrupo(r.Tipo)).ThenBy(r => !r.Seguro).ThenBy(r => r.Exibicao))
            {
                var it = new ListViewItem(new[] { r.Exibicao, r.Seguro ? "Seguro" : "Verificar", r.Motivo }, grupos[r.Tipo])
                {
                    Tag = r,
                    Checked = r.Seguro,
                    ToolTipText = r.Exibicao
                };
                if (!r.Seguro) it.ForeColor = CorVerificar;
                lista.Items.Add(it);
            }
            foreach (var g in grupos.Values.ToList())
                if (g.Items.Count == 0) lista.Groups.Remove(g);
                else g.Header = g.Header + " (" + g.Items.Count + ")";
            lista.DoubleClick += (s, e) => AbrirLocal();
            lista.ItemChecked += (s, e) => AtualizarContagem();

            var baixo = new Panel { Dock = DockStyle.Bottom, Height = Util.E(84) };
            lblStatus = new Label { AutoEllipsis = true, Location = new Point(Util.E(10), Util.E(6)), Size = new Size(Util.E(980), Util.E(22)), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            chkLixeira = new CheckBox { Text = "Mandar arquivos e pastas para a Lixeira (recomendado)", Checked = true, AutoSize = true, Location = new Point(Util.E(10), Util.E(46)) };
            var fluxo = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Right, Width = Util.E(560), Padding = new Padding(0, Util.E(38), Util.E(6), 0) };
            var fechar = new Button { Text = "Fechar", Size = new Size(Util.E(90), Util.E(34)) };
            btnExcluir = new Button { Text = "Excluir marcados", Size = new Size(Util.E(150), Util.E(34)), BackColor = Color.FromArgb(196, 43, 28), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnExcluir.FlatAppearance.BorderSize = 0;
            var nenhum = new Button { Text = "Nenhum", Size = new Size(Util.E(80), Util.E(34)) };
            var todos = new Button { Text = "Todos", Size = new Size(Util.E(80), Util.E(34)) };
            var seguros = new Button { Text = "Só os seguros", Size = new Size(Util.E(120), Util.E(34)) };
            fechar.Click += (s, e) => Close();
            btnExcluir.Click += Excluir;
            nenhum.Click += (s, e) => Marcar(r => false);
            todos.Click += (s, e) => Marcar(r => true);
            seguros.Click += (s, e) => Marcar(r => r.Seguro);
            fluxo.Controls.AddRange(new Control[] { fechar, btnExcluir, nenhum, todos, seguros });
            baixo.Controls.Add(fluxo);
            baixo.Controls.Add(lblStatus);
            baixo.Controls.Add(chkLixeira);

            var menu = new ContextMenuStrip();
            menu.Items.Add("Abrir local", null, (s, e) => AbrirLocal());
            menu.Items.Add("Copiar caminho", null, (s, e) => { if (lista.SelectedItems.Count > 0) Clipboard.SetText(((Resto)lista.SelectedItems[0].Tag).Exibicao); });
            lista.ContextMenuStrip = menu;

            Controls.Add(lista);
            Controls.Add(topo);
            Controls.Add(baixo);
            AcceptButton = null;
            CancelButton = fechar;
            AtualizarContagem();
        }

        static int OrdemGrupo(TipoResto t)
        {
            switch (t)
            {
                case TipoResto.Pasta: return 0;
                case TipoResto.Arquivo: return 1;
                case TipoResto.ChaveRegistro: return 2;
                case TipoResto.ValorRegistro: return 3;
                case TipoResto.Servico: return 4;
                case TipoResto.Tarefa: return 5;
                default: return 6;
            }
        }

        void Marcar(Func<Resto, bool> f)
        {
            lista.BeginUpdate();
            foreach (ListViewItem it in lista.Items) it.Checked = f((Resto)it.Tag);
            lista.EndUpdate();
            AtualizarContagem();
        }

        IEnumerable<Resto> Marcados() { return lista.CheckedItems.Cast<ListViewItem>().Select(i => (Resto)i.Tag); }

        void AtualizarContagem()
        {
            int n = lista.CheckedItems.Count;
            lblStatus.Text = lista.Items.Count + " itens encontrados, " + n + " marcados para excluir.";
            btnExcluir.Enabled = n > 0;
        }

        void AbrirLocal()
        {
            if (lista.SelectedItems.Count == 0) return;
            var r = (Resto)lista.SelectedItems[0].Tag;
            switch (r.Tipo)
            {
                case TipoResto.Pasta:
                case TipoResto.Arquivo: Util.AbrirNoExplorer(r.Caminho); break;
                case TipoResto.ChaveRegistro:
                case TipoResto.ValorRegistro:
                case TipoResto.RegraFirewall: Util.AbrirNoRegedit(Util.NomeHive(r.Hive) + "\\" + r.SubChave); break;
                case TipoResto.Servico: Util.AbrirNoRegedit(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + r.Caminho); break;
                case TipoResto.Tarefa: try { Process.Start("taskschd.msc"); } catch { } break;
            }
        }

        async void Excluir(object sender, EventArgs e)
        {
            var itens = Marcados().ToList();
            if (itens.Count == 0) return;
            int verificar = itens.Count(i => !i.Seguro);
            string msg = "Excluir " + itens.Count + " itens marcados?\n\n" +
                (verificar > 0 ? "Atenção: " + verificar + " deles estão como \"Verificar\" — confirme que são mesmo deste programa.\n\n" : "") +
                "• Programas que estiverem rodando dessas pastas serão fechados.\n" +
                "• O registro ganha um backup (.reg) antes de ser alterado.\n" +
                (chkLixeira.Checked ? "• Arquivos e pastas vão para a Lixeira." : "• Arquivos e pastas serão apagados definitivamente.");
            if (MessageBox.Show(this, msg, "Confirmar exclusão", MessageBoxButtons.YesNo, verificar > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;

            bool lixeira = chkLixeira.Checked;
            Enabled = false;
            UseWaitCursor = true;
            Remocao rem = null;
            try
            {
                rem = new Remocao(p.Nome);
                var remFinal = rem;
                await Util.EmSta(() =>
                {
                    remFinal.Executar(itens, lixeira, t => BeginInvoke(new Action(() => lblStatus.Text = "Removendo: " + t)));
                    return 0;
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Erro: " + ex.Message, "Desinstalador", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UseWaitCursor = false;
                Enabled = true;
            }
            if (rem == null) return;
            rem.Dispose();

            lista.BeginUpdate();
            foreach (ListViewItem it in lista.Items.Cast<ListViewItem>().ToList())
                if (((Resto)it.Tag).Removido) lista.Items.Remove(it);
            lista.EndUpdate();
            AtualizarContagem();

            string resumo = rem.Ok + " itens removidos.";
            if (rem.Pendentes > 0) resumo += "\n" + rem.Pendentes + " estavam em uso e serão apagados quando o Windows reiniciar.";
            if (rem.Falhas > 0) resumo += "\n\n" + rem.Falhas + " não puderam ser removidos:\n" + string.Join("\n", rem.Erros.Take(8)) + (rem.Erros.Count > 8 ? "\n..." : "");
            resumo += "\n\nBackup e registro do que foi feito:\n" + rem.PastaBackup + "\n\nAbrir a pasta de backup?";
            if (MessageBox.Show(this, resumo, "Concluído", MessageBoxButtons.YesNo, rem.Falhas > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information) == DialogResult.Yes)
                Util.AbrirNoExplorer(rem.PastaBackup);
            if (lista.Items.Count == 0) Close();
        }
    }
}
