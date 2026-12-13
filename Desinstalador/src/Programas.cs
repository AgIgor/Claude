using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Desinstalador
{
    public class ProgramaInstalado
    {
        public string Nome, Editor, Versao, PastaInstalacao, ComandoDesinstalar, ComandoSilencioso, Icone, NomeChave;
        public string CaminhoChave;          // caminho real na visão de 64 bits (com WOW6432Node quando for o caso)
        public RegistryHive Hive;
        public string Origem;                // "64 bits", "32 bits", "Usuário"
        public long TamanhoKB;
        public DateTime? Data;
        public bool EhMsi;
        public string CodigoMsi;

        public string ChaveCompleta { get { return Util.NomeHive(Hive) + "\\" + CaminhoChave; } }

        public bool ChaveAindaExiste() { return Util.ChaveExiste(Hive, CaminhoChave); }

        public override string ToString() { return Nome; }
    }

    static class ListaProgramas
    {
        const string UNINST = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        const string UNINST32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

        public static List<ProgramaInstalado> Carregar()
        {
            var lista = new List<ProgramaInstalado>();
            Ler(lista, RegistryHive.LocalMachine, UNINST, "64 bits");
            Ler(lista, RegistryHive.LocalMachine, UNINST32, "32 bits");
            Ler(lista, RegistryHive.CurrentUser, UNINST, "Usuário");
            Ler(lista, RegistryHive.CurrentUser, UNINST32, "Usuário");
            lista.Sort((a, b) => string.Compare(a.Nome, b.Nome, StringComparison.CurrentCultureIgnoreCase));
            return lista;
        }

        static void Ler(List<ProgramaInstalado> lista, RegistryHive h, string raiz, string origem)
        {
            using (var k = Util.Abrir(h, raiz))
            {
                if (k == null) return;
                foreach (string nome in k.GetSubKeyNames())
                {
                    try
                    {
                        using (var s = k.OpenSubKey(nome))
                        {
                            if (s == null) continue;
                            string exibir = Util.Texto(s, "DisplayName");
                            string desinst = Util.Texto(s, "UninstallString");
                            if (exibir == null || desinst == null) continue;
                            object sc = s.GetValue("SystemComponent");
                            if (sc is int && (int)sc == 1) continue;
                            if (Util.Texto(s, "ParentKeyName") != null) continue;
                            string tipo = Util.Texto(s, "ReleaseType") ?? "";
                            if (tipo.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 || tipo.IndexOf("Hotfix", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                            var p = new ProgramaInstalado
                            {
                                Nome = exibir,
                                Editor = Util.Texto(s, "Publisher") ?? "",
                                Versao = Util.Texto(s, "DisplayVersion") ?? "",
                                PastaInstalacao = Util.Texto(s, "InstallLocation"),
                                ComandoDesinstalar = desinst,
                                ComandoSilencioso = Util.Texto(s, "QuietUninstallString"),
                                Icone = Util.Texto(s, "DisplayIcon"),
                                NomeChave = nome,
                                CaminhoChave = raiz + "\\" + nome,
                                Hive = h,
                                Origem = origem
                            };
                            object tam = s.GetValue("EstimatedSize");
                            if (tam is int) p.TamanhoKB = (int)tam;
                            string data = Util.Texto(s, "InstallDate");
                            DateTime dt;
                            if (data != null && DateTime.TryParseExact(data, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) p.Data = dt;

                            object wi = s.GetValue("WindowsInstaller");
                            var guid = Regex.Match(nome + " " + desinst, @"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}");
                            p.EhMsi = ((wi is int && (int)wi == 1) || desinst.TrimStart('"').StartsWith("msiexec", StringComparison.OrdinalIgnoreCase)) && guid.Success;
                            if (p.EhMsi) p.CodigoMsi = guid.Value;
                            lista.Add(p);
                        }
                    }
                    catch { }
                }
            }
        }

        // Comando para rodar o desinstalador (MSI sempre com /x, nunca o /I que abre "modificar").
        public static void Comando(ProgramaInstalado p, out string exe, out string args)
        {
            if (p.EhMsi)
            {
                exe = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                args = "/x " + p.CodigoMsi;
                return;
            }
            Util.SepararComando(p.ComandoDesinstalar, out exe, out args);
        }
    }
}
