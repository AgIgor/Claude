using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Windows.Forms;

namespace Otimizador
{
    static class Programa
    {
        [STAThread]
        static int Main(string[] args)
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Util.Escala = g.DpiX / 96f;

            // Modo de teste: Otimizador.exe --relatorio saida.txt  (só lê, não muda nada)
            if (args.Length >= 2 && args[0] == "--relatorio")
            {
                var achados = new Analisador().Executar(null);
                File.WriteAllText(args[1], Relatorio(achados), new UTF8Encoding(true));
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Erro(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Erro(e.ExceptionObject as Exception);
            Application.Run(new FormPrincipal());
            return 0;
        }

        static void Erro(Exception ex)
        {
            try { File.AppendAllText(Path.Combine(Util.PastaDados, "erro.log"), DateTime.Now + "\r\n" + ex + "\r\n\r\n"); } catch { }
            MessageBox.Show("Erro inesperado: " + (ex == null ? "?" : ex.Message), "Otimizador", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        public static string Relatorio(List<Achado> achados)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Otimizador — relatório de " + DateTime.Now.ToString("dd/MM/yyyy HH:mm") + " — " + Environment.MachineName);
            sb.AppendLine(Resumo(achados));
            foreach (var cat in Analisador.Categorias)
            {
                var lista = achados.Where(a => a.Categoria == cat).ToList();
                if (lista.Count == 0) continue;
                sb.AppendLine();
                sb.AppendLine("==== " + cat.ToUpperInvariant() + " ====");
                foreach (var a in lista)
                {
                    sb.AppendLine();
                    sb.AppendLine("[" + Achado.NomeNivel(a.Nivel) + "] " + a.Titulo + ": " + a.Resultado);
                    if (a.Detalhe != "") foreach (var l in a.Detalhe.Split('\n')) sb.AppendLine("    " + l);
                    for (int i = 0; i < a.Passos.Count; i++) sb.AppendLine("    " + (i + 1) + ". " + a.Passos[i]);
                    if (a.Acao != null) sb.AppendLine("    > Ação disponível: " + a.Acao.Nome + (a.Acao.Automatica ? (a.Acao.Padrao ? " (automática)" : " (automática, desmarcada)") : ""));
                }
            }
            return sb.ToString();
        }

        public static string Resumo(List<Achado> achados)
        {
            Func<Nivel, int> c = n => achados.Count(a => a.Nivel == n);
            var partes = new List<string>();
            if (c(Nivel.Critico) > 0) partes.Add(c(Nivel.Critico) + " crítico(s)");
            if (c(Nivel.Atencao) > 0) partes.Add(c(Nivel.Atencao) + " de atenção");
            if (c(Nivel.Info) > 0) partes.Add(c(Nivel.Info) + " sugestão(ões)");
            partes.Add(c(Nivel.Ok) + " OK");
            return string.Join(" · ", partes);
        }

        // Ponto de restauração antes de mudar configurações. Pode falhar se a Proteção do Sistema estiver desligada.
        public static string PontoRestauracao(string descricao)
        {
            try
            {
                using (var mc = new ManagementClass(@"\\.\root\default", "SystemRestore", null))
                {
                    var r = mc.InvokeMethod("CreateRestorePoint", new object[] { descricao, 12, 100 });
                    uint cod = Convert.ToUInt32(r);
                    return cod == 0 ? "Ponto de restauração criado (ou já existia um de menos de 24 h)." : "Ponto de restauração não criado (código " + cod + "; a Proteção do Sistema pode estar desligada).";
                }
            }
            catch (Exception ex) { return "Ponto de restauração não criado: " + ex.Message; }
        }
    }
}
