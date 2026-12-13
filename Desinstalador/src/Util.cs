using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Desinstalador
{
    static class Util
    {
        public static float Escala = 1f;

        public static int E(int px) { return (int)Math.Round(px * Escala); }

        public static string NomeHive(RegistryHive h)
        {
            switch (h)
            {
                case RegistryHive.LocalMachine: return "HKEY_LOCAL_MACHINE";
                case RegistryHive.CurrentUser: return "HKEY_CURRENT_USER";
                case RegistryHive.ClassesRoot: return "HKEY_CLASSES_ROOT";
                case RegistryHive.Users: return "HKEY_USERS";
                default: return h.ToString();
            }
        }

        public static string SiglaHive(RegistryHive h)
        {
            switch (h)
            {
                case RegistryHive.LocalMachine: return "HKLM";
                case RegistryHive.CurrentUser: return "HKCU";
                case RegistryHive.ClassesRoot: return "HKCR";
                case RegistryHive.Users: return "HKU";
                default: return h.ToString();
            }
        }

        // Sempre na visão de 64 bits: os caminhos de 32 bits são acessados pelo nome real (WOW6432Node).
        public static RegistryKey Abrir(RegistryHive h, string sub, bool escrita)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(h, RegistryView.Registry64))
                    return b.OpenSubKey(sub, escrita);
            }
            catch { return null; }
        }

        public static RegistryKey Abrir(RegistryHive h, string sub) { return Abrir(h, sub, false); }

        public static bool ChaveExiste(RegistryHive h, string sub)
        {
            using (var k = Abrir(h, sub)) return k != null;
        }

        public static string Texto(RegistryKey k, string valor)
        {
            try
            {
                object o = k.GetValue(valor);
                if (o == null) return null;
                string s = o.ToString().Trim();
                return s.Length == 0 ? null : s;
            }
            catch { return null; }
        }

        // Minúsculas, sem acentos, só letras e números ("+" vira "plus" para Notepad++ etc.).
        public static string Normalizar(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (c == '+') sb.Append("plus");
                else if (char.IsLetterOrDigit(c)) sb.Append(c);
            }
            return sb.ToString();
        }

        // Tira aspas, índice de ícone (",0") e expande variáveis.
        public static string LimparCaminho(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = Environment.ExpandEnvironmentVariables(s.Trim());
            if (s.StartsWith("\""))
            {
                int f = s.IndexOf('"', 1);
                s = f > 0 ? s.Substring(1, f - 1) : s.Substring(1);
            }
            else
            {
                int v = s.LastIndexOf(',');
                if (v > 2 && Regex.IsMatch(s.Substring(v + 1).Trim(), @"^-?\d+$")) s = s.Substring(0, v);
            }
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }

        public static string NormalizarPasta(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            try
            {
                s = s.Trim().Trim('"');
                if (s.Length == 2 && s[1] == ':') s += "\\";
                if (!Path.IsPathRooted(s) || s.StartsWith("\\\\")) return null;
                s = Path.GetFullPath(s);
                if (s.Length > 3) s = s.TrimEnd('\\');
                return s;
            }
            catch { return null; }
        }

        // caminho é igual a pasta ou fica dentro dela
        public static bool Dentro(string caminho, string pasta)
        {
            if (string.IsNullOrEmpty(caminho) || string.IsNullOrEmpty(pasta)) return false;
            if (caminho.Equals(pasta, StringComparison.OrdinalIgnoreCase)) return true;
            string p = pasta.EndsWith("\\") ? pasta : pasta + "\\";
            return caminho.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }

        // Separa uma linha de comando em executável e argumentos.
        public static void SepararComando(string cmd, out string exe, out string args)
        {
            exe = null; args = "";
            if (string.IsNullOrWhiteSpace(cmd)) return;
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\""))
            {
                int f = cmd.IndexOf('"', 1);
                if (f < 0) { exe = cmd.Trim('"'); return; }
                exe = cmd.Substring(1, f - 1);
                args = cmd.Substring(f + 1).Trim();
                return;
            }
            var m = Regex.Match(cmd, @"^(.+?\.(exe|cmd|bat|com|sys|dll))(\s+|$)", RegexOptions.IgnoreCase);
            if (m.Success) { exe = m.Groups[1].Value; args = cmd.Substring(m.Length).Trim(); return; }
            int e = cmd.IndexOf(' ');
            if (e < 0) exe = cmd;
            else { exe = cmd.Substring(0, e); args = cmd.Substring(e + 1).Trim(); }
        }

        public static string TamanhoTexto(long kb)
        {
            if (kb <= 0) return "";
            if (kb < 1024) return kb + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString(mb < 10 ? "0.0" : "0") + " MB";
            return (mb / 1024.0).ToString("0.0") + " GB";
        }

        // Executa um programa de linha de comando escondido; devolve o código de saída.
        public static int Rodar(string exe, string args, out string saida)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
                StandardErrorEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            };
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } saida = o + "(tempo esgotado)"; return -1; }
                saida = (o + " " + err.Result).Trim();
                return p.ExitCode;
            }
        }

        // Shell (lixeira, atalhos) prefere thread STA.
        public static Task<T> EmSta<T>(Func<T> f)
        {
            var tcs = new TaskCompletionSource<T>();
            var t = new Thread(() =>
            {
                try { tcs.SetResult(f()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            return tcs.Task;
        }

        public static void AbrirNoRegedit(string caminhoCompleto)
        {
            try
            {
                string raiz = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? "Computador\\" : "Computer\\";
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit"))
                    k.SetValue("LastKey", raiz + caminhoCompleto);
                Process.Start(new ProcessStartInfo("regedit.exe", "-m") { UseShellExecute = true });
            }
            catch { }
        }

        public static void AbrirNoExplorer(string caminho)
        {
            try
            {
                if (Directory.Exists(caminho)) Process.Start("explorer.exe", "\"" + caminho + "\"");
                else if (File.Exists(caminho)) Process.Start("explorer.exe", "/select,\"" + caminho + "\"");
                else
                {
                    string pai = Path.GetDirectoryName(caminho);
                    if (pai != null && Directory.Exists(pai)) Process.Start("explorer.exe", "\"" + pai + "\"");
                }
            }
            catch { }
        }

        public static string PastaDados
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Desinstalador");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint ExtractIconEx(string arquivo, int indice, IntPtr[] grandes, IntPtr[] pequenos, uint n);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr h);

        public static System.Drawing.Bitmap Icone(string displayIcon)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(displayIcon)) return null;
                string s = Environment.ExpandEnvironmentVariables(displayIcon.Trim());
                int indice = 0;
                if (s.StartsWith("\"")) { int f = s.IndexOf('"', 1); if (f > 0) { string resto = s.Substring(f + 1).Trim().TrimStart(','); int.TryParse(resto, out indice); s = s.Substring(1, f - 1); } }
                else
                {
                    int v = s.LastIndexOf(',');
                    if (v > 2 && int.TryParse(s.Substring(v + 1).Trim(), out indice)) s = s.Substring(0, v);
                }
                s = s.Trim('"', ' ');
                if (!File.Exists(s)) return null;
                if (s.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                    using (var ic = new System.Drawing.Icon(s, 32, 32)) return ic.ToBitmap();
                var g = new IntPtr[1];
                if (ExtractIconEx(s, indice, g, null, 1) == 0 || g[0] == IntPtr.Zero)
                {
                    if (indice == 0 || ExtractIconEx(s, 0, g, null, 1) == 0 || g[0] == IntPtr.Zero) return null;
                }
                try { using (var ic = System.Drawing.Icon.FromHandle(g[0])) return ic.ToBitmap(); }
                finally { DestroyIcon(g[0]); }
            }
            catch { return null; }
        }
    }
}
