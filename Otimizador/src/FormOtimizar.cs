using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Otimizador
{
    class FormOtimizar : Form
    {
        readonly List<Achado> itens;
        readonly CheckedListBox marcar;
        readonly TextBox log;
        readonly Label descricao;
        readonly Button btnExecutar, btnFechar;
        bool rodando;
        public bool Executou;

        public FormOtimizar(List<Achado> disponiveis)
        {
            itens = disponiveis.OrderByDescending(a => a.Acao.Padrao).ThenByDescending(a => a.Nivel).ToList();
            Text = "Otimizar automaticamente";
            Font = new Font("Segoe UI", 9.75f);
            ClientSize = new Size(Util.E(760), Util.E(560));
            MinimumSize = new Size(Util.E(600), Util.E(440));
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowIcon = false;

            var topo = new Label
            {
                Dock = DockStyle.Top,
                Height = Util.E(58),
                Padding = new Padding(Util.E(12), Util.E(8), Util.E(12), 0),
                Text = "Marque o que deve ser feito. Já vêm marcadas só as correções seguras; as desmarcadas apagam algo que você talvez queira guardar ou mudam algo que é questão de gosto. Antes de mudar configurações do Windows é criado um ponto de restauração."
            };
            marcar = new CheckedListBox { Dock = DockStyle.Top, Height = Util.E(190), CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
            foreach (var a in itens) marcar.Items.Add("[" + Achado.NomeNivel(a.Nivel) + "]  " + a.Acao.Nome, a.Acao.Padrao);
            descricao = new Label { Dock = DockStyle.Top, Height = Util.E(62), Padding = new Padding(Util.E(12), Util.E(6), Util.E(12), 0), ForeColor = Color.FromArgb(70, 70, 70) };
            log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.FromArgb(250, 250, 250), Font = new Font("Consolas", 9f) };

            var baixo = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Util.E(52), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(Util.E(8)) };
            btnFechar = new Button { Text = "Fechar", Size = new Size(Util.E(100), Util.E(34)) };
            btnExecutar = new Button { Text = "Executar marcados", Size = new Size(Util.E(170), Util.E(34)), BackColor = Color.FromArgb(0, 120, 212), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 9.75f) };
            btnExecutar.FlatAppearance.BorderSize = 0;
            baixo.Controls.Add(btnFechar);
            baixo.Controls.Add(btnExecutar);

            var meio = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Util.E(12), 0, Util.E(12), 0) };
            meio.Controls.Add(log);
            meio.Controls.Add(descricao);
            meio.Controls.Add(marcar);

            Controls.Add(meio);
            Controls.Add(topo);
            Controls.Add(baixo);
            AcceptButton = btnExecutar;
            CancelButton = btnFechar;

            marcar.SelectedIndexChanged += (s, e) =>
            {
                int i = marcar.SelectedIndex;
                descricao.Text = i < 0 ? "" : itens[i].Acao.Descricao;
            };
            btnExecutar.Click += (s, e) => Executar();
            btnFechar.Click += (s, e) => Close();
            FormClosing += (s, e) => { if (rodando) e.Cancel = true; };
            if (marcar.Items.Count > 0) marcar.SelectedIndex = 0;
        }

        void Log(string t)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => Log(t))); return; }
            log.AppendText(t.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n");
        }

        async void Executar()
        {
            var escolhidos = marcar.CheckedIndices.Cast<int>().Select(i => itens[i]).ToList();
            if (escolhidos.Count == 0) { Log("Nada marcado."); return; }
            rodando = true;
            btnExecutar.Enabled = btnFechar.Enabled = marcar.Enabled = false;
            UseWaitCursor = true;
            log.Clear();
            await Task.Run(() =>
            {
                if (escolhidos.Any(a => a.Acao.MudaConfig))
                {
                    Log("Criando ponto de restauração...");
                    Log(Programa.PontoRestauracao("Otimizador: otimização automática"));
                }
                foreach (var a in escolhidos)
                {
                    Log("");
                    Log("> " + a.Acao.Nome);
                    try { Log("  " + a.Acao.Executar(m => Log("    " + m))); }
                    catch (Exception ex) { Log("  ERRO: " + ex.Message); }
                }
                Log("");
                Log("Concluído. Itens que pedem reinício passam a valer depois de reiniciar o PC.");
            });
            Executou = true;
            rodando = false;
            UseWaitCursor = false;
            btnFechar.Enabled = true;
            btnFechar.Text = "Fechar e reanalisar";
            btnFechar.Width = Util.E(170);
        }
    }
}
