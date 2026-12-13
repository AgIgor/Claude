using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Desinstalador
{
    // Roda o desinstalador do programa e espera ele (e os processos que ele abrir) terminar.
    // OK = terminou; Ignore = remover à força; Cancel = desistiu.
    class FormAguarde : Form
    {
        readonly ProgramaInstalado p;
        readonly Label lbl;
        readonly Timer timer = new Timer { Interval = 1000 };
        Process proc;
        DateTime inicio;
        string nomeExe;
        int calmos;

        public FormAguarde(ProgramaInstalado p)
        {
            this.p = p;
            Text = "Desinstalando";
            Font = new Font("Segoe UI", 9.75f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Util.E(480), Util.E(170));
            ShowInTaskbar = false;

            lbl = new Label
            {
                Text = "Rodando o desinstalador de \"" + p.Nome + "\"...\n\nSiga as telas do desinstalador. Quando ele terminar, a busca por restos começa sozinha.",
                Location = new Point(Util.E(16), Util.E(14)),
                Size = new Size(Util.E(448), Util.E(80))
            };
            var barra = new ProgressBar { Style = ProgressBarStyle.Marquee, Location = new Point(Util.E(16), Util.E(96)), Size = new Size(Util.E(448), Util.E(14)) };
            var pronto = new Button { Text = "Já terminou — procurar restos", Location = new Point(Util.E(16), Util.E(124)), Size = new Size(Util.E(250), Util.E(32)) };
            var cancelar = new Button { Text = "Cancelar", Location = new Point(Util.E(364), Util.E(124)), Size = new Size(Util.E(100), Util.E(32)) };
            pronto.Click += (s, e) => Fechar(DialogResult.OK);
            cancelar.Click += (s, e) => Fechar(DialogResult.Cancel);
            Controls.AddRange(new Control[] { lbl, barra, pronto, cancelar });
            timer.Tick += Verificar;
        }

        void Fechar(DialogResult r) { timer.Stop(); DialogResult = r; }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            string exe, args;
            ListaProgramas.Comando(p, out exe, out args);
            nomeExe = exe == null ? "" : Path.GetFileNameWithoutExtension(exe);
            try
            {
                if (exe == null) throw new Exception("o programa não informa um desinstalador.");
                if (Path.IsPathRooted(exe) && !File.Exists(exe)) throw new FileNotFoundException("o desinstalador não existe mais:\n" + exe);
                inicio = DateTime.Now;
                proc = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = SafeDir(exe) });
                timer.Start();
            }
            catch (Exception ex)
            {
                var r = MessageBox.Show(this,
                    "Não foi possível abrir o desinstalador: " + ex.Message +
                    "\n\nQuer remover à força? O Desinstalador procura a pasta, os registros e os atalhos do programa para você escolher o que apagar.",
                    "Desinstalador não encontrado", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                Fechar(r == DialogResult.Yes ? DialogResult.Ignore : DialogResult.Cancel);
            }
        }

        static string SafeDir(string exe)
        {
            try
            {
                string d = Path.GetDirectoryName(exe);
                return !string.IsNullOrEmpty(d) && Directory.Exists(d) ? d : Environment.SystemDirectory;
            }
            catch { return Environment.SystemDirectory; }
        }

        void Verificar(object sender, EventArgs e)
        {
            bool principal = false;
            try { principal = proc != null && !proc.HasExited; } catch { }
            if (principal || OutroDesinstaladorRodando()) { calmos = 0; return; }
            if (++calmos >= 3) Fechar(DialogResult.OK);
        }

        // Muitos desinstaladores (NSIS, Inno Setup) se copiam para a pasta temporária e saem logo.
        bool OutroDesinstaladorRodando()
        {
            string temp = Path.GetTempPath();
            int eu = Process.GetCurrentProcess().Id;
            foreach (var pr in Process.GetProcesses())
            {
                try
                {
                    if (pr.Id == eu || pr.Id <= 4) continue;
                    string n = pr.ProcessName.ToLowerInvariant();
                    if (n == "msiexec") continue; // o serviço do Windows Installer fica aberto por minutos
                    DateTime st;
                    try { st = pr.StartTime; } catch { continue; }
                    if (st < inicio.AddSeconds(-2)) continue;
                    if (Regex.IsMatch(n, @"^(au_|un_a|unins\d*|_iu\w+|uninst\w*|uninstall\w*|\w*uninstall\w*|un|setup|\w*setup|installer)$")) return true;
                    if (nomeExe.Length > 0 && n == nomeExe.ToLowerInvariant()) return true;
                    try { if (pr.MainModule.FileName.StartsWith(temp, StringComparison.OrdinalIgnoreCase)) return true; } catch { }
                }
                catch { }
                finally { pr.Dispose(); }
            }
            return false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            timer.Stop();
            base.OnFormClosing(e);
        }
    }
}
