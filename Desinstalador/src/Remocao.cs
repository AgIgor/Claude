using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Desinstalador
{
    // Apaga os restos escolhidos. Antes de mexer no registro exporta um .reg para a pasta de backup.
    class Remocao : IDisposable
    {
        public readonly string PastaBackup;
        public int Ok, Falhas, Pendentes;
        public readonly List<string> Erros = new List<string>();
        readonly StreamWriter log;
        int nReg;

        public Remocao(string nomePrograma)
        {
            string seguro = Regex.Replace(nomePrograma ?? "programa", @"[^\w\- ]", "_").Trim();
            if (seguro.Length > 40) seguro = seguro.Substring(0, 40).Trim();
            PastaBackup = Path.Combine(Util.PastaDados, "Backups", DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + " " + seguro);
            Directory.CreateDirectory(PastaBackup);
            log = new StreamWriter(Path.Combine(PastaBackup, "log.txt"), true, new UTF8Encoding(true));
            log.AutoFlush = true;
            Log("Remoção de restos de: " + nomePrograma);
            Log("Para desfazer o registro, dê dois cliques nos arquivos .reg desta pasta. Arquivos foram para a Lixeira (se essa opção estava marcada).");
            Log("");
        }

        public void Dispose() { log.Dispose(); }

        void Log(string s) { try { log.WriteLine(s.Length == 0 ? "" : DateTime.Now.ToString("HH:mm:ss") + "  " + s); } catch { } }

        public void Executar(List<Resto> itens, bool lixeira, Action<string> progresso)
        {
            var pastas = itens.Where(i => i.Tipo == TipoResto.Pasta || i.Tipo == TipoResto.Arquivo).Select(i => i.Caminho).ToList();
            if (pastas.Count > 0) { progresso("Fechando programas que rodam dessas pastas..."); FecharProcessos(pastas); }

            foreach (var r in itens.OrderBy(i => (int)i.Tipo))
            {
                progresso(r.Exibicao);
                try
                {
                    bool pendente = Remover(r, lixeira);
                    r.Removido = true;
                    if (pendente) { Pendentes++; Log("PENDENTE (sai ao reiniciar)  " + r.Exibicao); }
                    else { Ok++; Log("OK  " + r.Exibicao); }
                }
                catch (Exception ex)
                {
                    Falhas++;
                    Erros.Add(r.Exibicao + "\n    " + ex.Message);
                    Log("ERRO  " + r.Exibicao + "  —  " + ex.Message);
                }
            }
            Log("");
            Log("Removidos: " + Ok + "   Pendentes até reiniciar: " + Pendentes + "   Falhas: " + Falhas);
        }

        bool Remover(Resto r, bool lixeira)
        {
            switch (r.Tipo)
            {
                case TipoResto.Servico: RemoverServico(r.Caminho); return false;
                case TipoResto.Tarefa: RemoverTarefa(r.Caminho); return false;
                case TipoResto.RegraFirewall: RemoverFirewall(r); return false;
                case TipoResto.ValorRegistro: RemoverValor(r); return false;
                case TipoResto.ChaveRegistro: RemoverChave(r.Hive, r.SubChave); return false;
                case TipoResto.Arquivo: return RemoverArquivo(r.Caminho, lixeira);
                case TipoResto.Pasta: return RemoverPasta(r.Caminho, lixeira);
            }
            return false;
        }

        // ---------- registro ----------

        void Exportar(RegistryHive h, string sub)
        {
            if (!Util.ChaveExiste(h, sub)) return;
            nReg++;
            string nome = Regex.Replace(sub.Split('\\').Last(), @"[^\w\-. ]", "_");
            string arq = Path.Combine(PastaBackup, nReg.ToString("000") + " " + nome + ".reg");
            string saida;
            int c = Util.Rodar("reg.exe", "export \"" + Util.SiglaHive(h) + "\\" + sub + "\" \"" + arq + "\" /y /reg:64", out saida);
            if (c != 0) throw new Exception("não consegui fazer o backup da chave (" + saida + "); nada foi apagado");
            Log("backup: " + Path.GetFileName(arq));
        }

        void RemoverChave(RegistryHive h, string sub)
        {
            if (!Util.ChaveExiste(h, sub)) return;
            Exportar(h, sub);
            using (var b = RegistryKey.OpenBaseKey(h, RegistryView.Registry64))
                b.DeleteSubKeyTree(sub, false);
            if (Util.ChaveExiste(h, sub)) throw new Exception("a chave continua lá (sem permissão?)");
        }

        void RemoverValor(Resto r)
        {
            using (var k = Util.Abrir(r.Hive, r.SubChave, true))
            {
                if (k == null || k.GetValue(r.NomeValor) == null) return;
                Exportar(r.Hive, r.SubChave);
                Log("valor apagado: [" + r.NomeValor + "] = " + Convert.ToString(k.GetValue(r.NomeValor)));
                k.DeleteValue(r.NomeValor, false);
            }
        }

        // ---------- serviço, tarefa, firewall ----------

        void RemoverServico(string nome)
        {
            string sub = @"SYSTEM\CurrentControlSet\Services\" + nome;
            if (!Util.ChaveExiste(RegistryHive.LocalMachine, sub)) return;
            Exportar(RegistryHive.LocalMachine, sub);
            try
            {
                using (var sc = new ServiceController(nome))
                    if (sc.Status != ServiceControllerStatus.Stopped)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                    }
            }
            catch { }
            string saida;
            int c = Util.Rodar("sc.exe", "delete \"" + nome + "\"", out saida);
            if (c != 0 && c != 1072 && c != 1060) throw new Exception("sc delete falhou: " + saida);
        }

        void RemoverTarefa(string caminho)
        {
            string arq = Path.Combine(Environment.SystemDirectory, "Tasks") + caminho;
            if (File.Exists(arq))
            {
                try { File.Copy(arq, Path.Combine(PastaBackup, "tarefa " + Path.GetFileName(arq) + ".xml"), true); } catch { }
            }
            string saida;
            int c = Util.Rodar("schtasks.exe", "/Delete /TN \"" + caminho + "\" /F", out saida);
            if (c != 0 && File.Exists(arq)) throw new Exception("schtasks falhou: " + saida);
        }

        void RemoverFirewall(Resto r)
        {
            using (var k = Util.Abrir(r.Hive, r.SubChave))
            {
                if (k == null || k.GetValue(r.NomeValor) == null) return;
                Log("regra de firewall: [" + r.NomeValor + "] = " + Convert.ToString(k.GetValue(r.NomeValor)));
            }
            string saida;
            Util.Rodar("powershell.exe", "-NoProfile -NonInteractive -Command \"Remove-NetFirewallRule -Name '" + r.NomeValor.Replace("'", "''") + "' -ErrorAction Stop\"", out saida);
            using (var k = Util.Abrir(r.Hive, r.SubChave, true))
                if (k != null && k.GetValue(r.NomeValor) != null) k.DeleteValue(r.NomeValor, false);
        }

        // ---------- arquivos ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool MoveFileEx(string origem, string destino, int flags);

        static bool ParaLixeira(string caminho)
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc = 3, // FO_DELETE
                pFrom = caminho + "\0",
                fFlags = 0x0004 | 0x0010 | 0x0040 | 0x0400 // SILENT | NOCONFIRMATION | ALLOWUNDO | NOERRORUI
            };
            return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        bool RemoverArquivo(string caminho, bool lixeira)
        {
            if (!File.Exists(caminho)) return false;
            if (lixeira) ParaLixeira(caminho);
            if (!File.Exists(caminho)) return false;
            try { File.SetAttributes(caminho, FileAttributes.Normal); File.Delete(caminho); return false; }
            catch
            {
                if (MoveFileEx(caminho, null, 4)) return true;
                throw;
            }
        }

        bool RemoverPasta(string caminho, bool lixeira)
        {
            if (!Directory.Exists(caminho)) return false;
            if (lixeira) ParaLixeira(caminho);
            if (!Directory.Exists(caminho)) return false;
            int pend = 0;
            ApagarTudo(caminho, ref pend);
            if (Directory.Exists(caminho) && pend == 0) throw new Exception("não foi possível apagar a pasta inteira");
            return Directory.Exists(caminho);
        }

        // Apaga o que der; o que estiver travado fica marcado para sumir ao reiniciar.
        // Junções/links são removidos sem entrar neles.
        void ApagarTudo(string dir, ref int pend)
        {
            string[] arqs = new string[0], subs = new string[0];
            try { arqs = Directory.GetFiles(dir); } catch { }
            try { subs = Directory.GetDirectories(dir); } catch { }
            foreach (var a in arqs)
            {
                try { File.SetAttributes(a, FileAttributes.Normal); File.Delete(a); }
                catch { if (MoveFileEx(a, null, 4)) pend++; }
            }
            foreach (var s in subs)
            {
                bool link = false;
                try { link = (File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0; } catch { }
                if (link) { try { Directory.Delete(s, false); } catch { } continue; }
                ApagarTudo(s, ref pend);
            }
            try { File.SetAttributes(dir, FileAttributes.Directory); Directory.Delete(dir, false); }
            catch { if (MoveFileEx(dir, null, 4)) pend++; }
        }

        void FecharProcessos(List<string> pastas)
        {
            int eu = Process.GetCurrentProcess().Id;
            foreach (var pr in Process.GetProcesses())
            {
                try
                {
                    if (pr.Id == eu || pr.Id <= 4) continue;
                    string exe = pr.MainModule.FileName;
                    if (pastas.Any(d => Util.Dentro(exe, d)))
                    {
                        Log("fechando processo: " + pr.ProcessName + " (" + exe + ")");
                        pr.Kill();
                        pr.WaitForExit(5000);
                    }
                }
                catch { }
                finally { pr.Dispose(); }
            }
        }
    }
}
