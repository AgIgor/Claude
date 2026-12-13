using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Otimizador
{
    static class Util
    {
        public static float Escala = 1f;
        public static int E(int v) { return (int)Math.Round(v * Escala); }

        public static string PastaDados
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Otimizador");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string Bytes(long b)
        {
            if (b < 0) b = 0;
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double v = b; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(i == 0 ? "0" : v >= 100 ? "0" : "0.0", CultureInfo.GetCultureInfo("pt-BR")) + " " + u[i];
        }

        public static string Pct(double fracao)
        {
            return (fracao * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        // ---------- processos ----------

        public static string Rodar(string exe, string args, int timeoutMs, out int codigo)
        {
            codigo = -1;
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            try
            {
                var oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                psi.StandardOutputEncoding = oem;
                psi.StandardErrorEncoding = oem;
            }
            catch { }
            using (var p = Process.Start(psi))
            {
                var sb = new StringBuilder();
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return sb.ToString() + "\r\n(tempo esgotado)"; }
                p.WaitForExit();
                codigo = p.ExitCode;
                return sb.ToString();
            }
        }

        public static string Rodar(string exe, string args)
        {
            int c; return Rodar(exe, args, 60000, out c);
        }

        // Roda um script PowerShell sem problemas de aspas (EncodedCommand).
        public static string PowerShell(string script, int timeoutMs)
        {
            string cod = Convert.ToBase64String(Encoding.Unicode.GetBytes("[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script));
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + cod)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                var saida = new StringBuilder();
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (saida) saida.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                else p.WaitForExit();
                return saida.ToString();
            }
        }

        public static void Abrir(string alvo)
        {
            try { Process.Start(new ProcessStartInfo(alvo) { UseShellExecute = true }); } catch { }
        }

        // ---------- WMI ----------

        public static List<ManagementBaseObject> Wmi(string ns, string consulta)
        {
            var r = new List<ManagementBaseObject>();
            using (var s = new ManagementObjectSearcher(ns, consulta))
            using (var col = s.Get())
                foreach (ManagementBaseObject o in col) r.Add(o);
            return r;
        }

        public static long L(object v) { try { return v == null ? 0 : Convert.ToInt64(v); } catch { return 0; } }
        public static string S(object v)
        {
            if (v == null) return "";
            var sb = new StringBuilder();
            foreach (char c in v.ToString()) if (!char.IsControl(c)) sb.Append(c);
            return sb.ToString().Trim();
        }

        // ---------- registro ----------

        public static object Reg(RegistryHive hive, string caminho, string nome)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (var k = b.OpenSubKey(caminho))
                    return k == null ? null : k.GetValue(nome);
            }
            catch { return null; }
        }

        public static bool RegExiste(RegistryHive hive, string caminho)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (var k = b.OpenSubKey(caminho))
                    return k != null;
            }
            catch { return false; }
        }

        // ---------- arquivos ----------

        // Soma o tamanho dos arquivos (sem seguir junções/links).
        public static long TamanhoPasta(string pasta, int diasMin, out int arquivos)
        {
            arquivos = 0;
            long total = 0;
            if (!Directory.Exists(pasta)) return 0;
            DateTime limite = DateTime.Now.AddDays(-diasMin);
            var pilha = new Stack<string>();
            pilha.Push(pasta);
            while (pilha.Count > 0)
            {
                string d = pilha.Pop();
                try
                {
                    foreach (var f in new DirectoryInfo(d).EnumerateFileSystemInfos())
                    {
                        if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if ((f.Attributes & FileAttributes.Directory) != 0) { pilha.Push(f.FullName); continue; }
                        var fi = (FileInfo)f;
                        if (diasMin > 0 && fi.LastWriteTime > limite) continue;
                        total += fi.Length;
                        arquivos++;
                    }
                }
                catch { }
            }
            return total;
        }

        // Apaga arquivos com mais de diasMin dias; arquivos em uso são pulados.
        public static long LimparPasta(string pasta, int diasMin, ref int apagados, ref int emUso)
        {
            long liberado = 0;
            if (!Directory.Exists(pasta)) return 0;
            DateTime limite = DateTime.Now.AddDays(-diasMin);
            var pastas = new List<string>();
            var pilha = new Stack<string>();
            pilha.Push(pasta);
            while (pilha.Count > 0)
            {
                string d = pilha.Pop();
                try
                {
                    foreach (var f in new DirectoryInfo(d).EnumerateFileSystemInfos())
                    {
                        if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if ((f.Attributes & FileAttributes.Directory) != 0) { pilha.Push(f.FullName); pastas.Add(f.FullName); continue; }
                        var fi = (FileInfo)f;
                        if (diasMin > 0 && fi.LastWriteTime > limite) continue;
                        try
                        {
                            long t = fi.Length;
                            if ((fi.Attributes & FileAttributes.ReadOnly) != 0) fi.Attributes = FileAttributes.Normal;
                            fi.Delete();
                            liberado += t;
                            apagados++;
                        }
                        catch { emUso++; }
                    }
                }
                catch { }
            }
            // remove as subpastas que ficaram vazias (das mais fundas para as mais rasas)
            pastas.Sort((a, b) => b.Length.CompareTo(a.Length));
            foreach (var d in pastas)
                try { if (Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d); } catch { }
            return liberado;
        }

        // ---------- API do Windows ----------

        [StructLayout(LayoutKind.Sequential)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX m);

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [DllImport("kernel32.dll")]
        public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        [StructLayout(LayoutKind.Sequential)]
        public struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHQueryRecycleBin(string raiz, ref SHQUERYRBINFO info);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHEmptyRecycleBin(IntPtr hwnd, string raiz, uint flags);

        [DllImport("powrprof.dll")]
        public static extern uint PowerReadACValueIndex(IntPtr raiz, ref Guid esquema, ref Guid sub, ref Guid config, out uint valor);
    }
}
