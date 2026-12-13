using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Desinstalador
{
    static class Programa
    {
        [STAThread]
        static int Main(string[] args)
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Util.Escala = g.DpiX / 96f;

            // Modo de teste: Desinstalador.exe --varrer "parte do nome" saida.txt
            // Só lista o que seria sugerido; não apaga nada.
            if (args.Length >= 3 && args[0] == "--varrer") return Relatorio(args[1], args[2]);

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
            MessageBox.Show("Erro inesperado: " + (ex == null ? "?" : ex.Message), "Desinstalador", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        static int Relatorio(string filtro, string saida)
        {
            var todos = ListaProgramas.Carregar();
            var sb = new StringBuilder();
            foreach (var p in todos.Where(x => filtro == "*" || x.Nome.IndexOf(filtro, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                sb.AppendLine("=== " + p.Nome + "  |  " + p.Editor + "  |  " + p.PastaInstalacao + "  |  " + p.ChaveCompleta);
                var v = new Varredura(p, todos.Where(o => o != p), true);
                foreach (var r in v.Executar())
                    sb.AppendLine("  [" + (r.Seguro ? "SEGURO " : "VERIFIC") + "] " + r.Tipo + ": " + r.Exibicao + "   (" + r.Motivo + ")");
                foreach (var a in v.Avisos) sb.AppendLine("  aviso: " + a);
                sb.AppendLine();
            }
            File.WriteAllText(saida, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }
    }
}
