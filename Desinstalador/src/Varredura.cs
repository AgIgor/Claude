using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Desinstalador
{
    public enum TipoResto { Servico, Tarefa, RegraFirewall, ValorRegistro, ChaveRegistro, Arquivo, Pasta }

    public class Resto
    {
        public TipoResto Tipo;
        public string Exibicao;
        public string Motivo;
        public bool Seguro;
        public string Caminho;        // arquivo/pasta, caminho da tarefa, nome do serviço ou id da regra
        public RegistryHive Hive;
        public string SubChave;
        public string NomeValor;
        public bool Removido;
    }

    // Procura o que um programa deixou para trás. Só olha; não apaga nada.
    class Varredura
    {
        static readonly HashSet<string> Genericos = new HashSet<string>(new[] {
            "microsoft","windows","common","commonfiles","shared","program","programs","programfiles","update","updater",
            "updates","app","apps","application","applications","software","driver","drivers","tool","tools","games","game",
            "data","temp","tmp","cache","caches","config","settings","user","users","system","runtime","runtimes","package",
            "packages","setup","install","installer","installers","uninstall","uninstaller","bin","lib","libs","plugin","plugins",
            "launcher","service","services","helper","client","server","default","local","roaming","locallow","documents",
            "desktop","downloads","music","pictures","videos","public","appdata","programdata","logs","log","crashdumps",
            "backup","backups","profiles","profile","extensions","resources","assets","temporary","cookies","history",
            "components","framework","redistributable","library","x64","x86","win64","win32","free","pro","edition","home",
            "studio","manager","center","centre","suite","player","viewer","editor","browser","driverpack","beta","portable"
        });

        static readonly HashSet<string> SufixosEditor = new HashSet<string>(new[] {
            "inc","corp","corporation","ltd","limited","llc","gmbh","co","sa","srl","sro","bv","ag","plc","ltda","company",
            "the","software","technologies","technology","foundation","group","sas","ab","oy","as","kg","pty","eireli","me","spa"
        });

        static readonly HashSet<string> RegProtegidos = new HashSet<string>(new[] {
            "Microsoft","Classes","Clients","Policies","RegisteredApplications","WOW6432Node","Windows","ODBC","Partner",
            "DefaultUserEnvironment","Setup","AppDataLow","System","Description","Hardware","Wow6432Node","Khronos","Intel"
        }, StringComparer.OrdinalIgnoreCase);

        readonly ProgramaInstalado p;
        readonly bool chaveSegura;
        readonly List<ProgramaInstalado> outros;
        readonly List<string> pastasOutros = new List<string>();
        readonly HashSet<string> fortes = new HashSet<string>(), fracas = new HashSet<string>();
        readonly HashSet<string> editor = new HashSet<string>();
        readonly HashSet<string> editoresOutros = new HashSet<string>();
        readonly List<string> protegidas = new List<string>();
        readonly List<Resto> res = new List<Resto>();
        readonly HashSet<string> vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Avisos = new List<string>();

        string pasta;          // pasta de instalação (pode não existir mais)
        bool pastaSegura;      // dá para usar a pasta como prova de que algo é do programa

        string pf, pf86, pd, appdata, local, locallow, progsUsuario, docs, menuUsuario, menuComum, desk, deskComum, win;

        public Varredura(ProgramaInstalado programa, IEnumerable<ProgramaInstalado> todos, bool chaveSegura)
        {
            p = programa;
            this.chaveSegura = chaveSegura;
            outros = todos.Where(o => o != p && !string.Equals(o.CaminhoChave, p.CaminhoChave, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var o in outros)
            {
                string po = Util.NormalizarPasta(Util.LimparCaminho(o.PastaInstalacao));
                if (po != null && po.Length > 3) pastasOutros.Add(po);
                foreach (var k in ChavesEditor(o.Editor)) editoresOutros.Add(k);
            }
            PrepararPastas();
            PrepararChaves();
        }

        // ---------- preparação ----------

        void PrepararPastas()
        {
            Func<Environment.SpecialFolder, string> sf = f => Util.NormalizarPasta(Environment.GetFolderPath(f));
            pf = sf(Environment.SpecialFolder.ProgramFiles);
            pf86 = sf(Environment.SpecialFolder.ProgramFilesX86);
            pd = sf(Environment.SpecialFolder.CommonApplicationData);
            appdata = sf(Environment.SpecialFolder.ApplicationData);
            local = sf(Environment.SpecialFolder.LocalApplicationData);
            locallow = local == null ? null : Util.NormalizarPasta(Path.Combine(Path.GetDirectoryName(local), "LocalLow"));
            progsUsuario = local == null ? null : Path.Combine(local, "Programs");
            docs = sf(Environment.SpecialFolder.MyDocuments);
            menuUsuario = sf(Environment.SpecialFolder.Programs);
            menuComum = sf(Environment.SpecialFolder.CommonPrograms);
            desk = sf(Environment.SpecialFolder.DesktopDirectory);
            deskComum = sf(Environment.SpecialFolder.CommonDesktopDirectory);
            win = sf(Environment.SpecialFolder.Windows);
            string perfil = sf(Environment.SpecialFolder.UserProfile);

            var lista = new List<string> {
                pf, pf86, pd, appdata, local, locallow, progsUsuario, docs, menuUsuario, menuComum, desk, deskComum, win, perfil,
                sf(Environment.SpecialFolder.CommonProgramFiles), sf(Environment.SpecialFolder.CommonProgramFilesX86),
                sf(Environment.SpecialFolder.System), sf(Environment.SpecialFolder.SystemX86),
                sf(Environment.SpecialFolder.StartMenu), sf(Environment.SpecialFolder.CommonStartMenu),
                sf(Environment.SpecialFolder.Startup), sf(Environment.SpecialFolder.CommonStartup),
                sf(Environment.SpecialFolder.CommonDocuments), sf(Environment.SpecialFolder.Favorites),
                sf(Environment.SpecialFolder.MyMusic), sf(Environment.SpecialFolder.MyPictures), sf(Environment.SpecialFolder.MyVideos),
                Util.NormalizarPasta(Path.GetTempPath()),
                Util.NormalizarPasta(AppDomain.CurrentDomain.BaseDirectory),
                Util.PastaDados
            };
            if (perfil != null)
            {
                lista.Add(Path.Combine(perfil, "AppData"));
                lista.Add(Path.Combine(perfil, "Downloads"));
                string usuarios = Path.GetDirectoryName(perfil);
                if (usuarios != null) lista.Add(usuarios);
            }
            if (pd != null) { lista.Add(Path.Combine(pd, "Microsoft")); lista.Add(Path.Combine(pd, "Package Cache")); }
            if (local != null) { lista.Add(Path.Combine(local, "Microsoft")); lista.Add(Path.Combine(local, "Packages")); lista.Add(Path.Combine(local, "Temp")); }
            if (appdata != null) lista.Add(Path.Combine(appdata, "Microsoft"));
            if (pf != null) { lista.Add(Path.Combine(pf, "WindowsApps")); lista.Add(Path.Combine(pf, "Windows Defender")); }
            try { foreach (var d in DriveInfo.GetDrives()) lista.Add(d.RootDirectory.FullName); } catch { }
            foreach (var x in lista) { string n = Util.NormalizarPasta(x); if (n != null) protegidas.Add(n); }
        }

        static string LimparNome(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"\(.*?\)|\[.*?\]", " ");
            s = Regex.Replace(s, @"\b[a-z]{2}-[A-Z]{2}\b", " ");
            s = Regex.Replace(s, @"\b(x64|x86|amd64|arm64|64[- ]?bits?|32[- ]?bits?|win(32|64))\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"(?<![\w-])v?\d+([.,_]\d+)*(?![\w-])", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-', ',', '–', ':');
            return s;
        }

        static IEnumerable<string> PalavrasEditor(string ed)
        {
            if (string.IsNullOrEmpty(ed)) return new string[0];
            return Regex.Split(ed, @"[\s,.]+").Select(Util.Normalizar).Where(w => w.Length > 0 && !SufixosEditor.Contains(w));
        }

        static List<string> ChavesEditor(string ed)
        {
            var r = new List<string>();
            var pal = PalavrasEditor(ed).ToList();
            if (pal.Count == 0) return r;
            string junto = string.Concat(pal);
            if (junto.Length >= 3 && !Genericos.Contains(junto)) r.Add(junto);
            if (pal[0].Length >= 3 && !Genericos.Contains(pal[0]) && pal[0] != junto) r.Add(pal[0]);
            return r;
        }

        void AddChave(HashSet<string> conj, string nome)
        {
            string n = Util.Normalizar(nome);
            // 3 letras só vale como nome completo do programa ("Git", "VLC")
            if (n.Length < 3 || (n.Length == 3 && conj != fortes)) return;
            if (Genericos.Contains(n) || n.All(char.IsDigit)) return;
            conj.Add(n);
        }

        void PrepararChaves()
        {
            foreach (var k in ChavesEditor(p.Editor)) editor.Add(k);

            string limpo = LimparNome(p.Nome);
            AddChave(fortes, limpo);
            AddChave(fortes, Regex.Replace(p.Nome, @"\(.*?\)", " "));

            // nome sem as palavras do editor no começo: "Mozilla Firefox" -> "Firefox"
            var palEd = new HashSet<string>(PalavrasEditor(p.Editor));
            var palNome = limpo.Split(' ').ToList();
            while (palNome.Count > 1 && palEd.Contains(Util.Normalizar(palNome[0]))) palNome.RemoveAt(0);
            string semEd = string.Join(" ", palNome);
            if (semEd != limpo) AddChave(fracas, semEd);

            DescobrirPasta();
            if (pasta != null)
            {
                string folha = Path.GetFileName(pasta);
                if (pastaSegura) AddChave(fortes, folha); else AddChave(fracas, folha);
            }

            string icone = Util.LimparCaminho(p.Icone);
            if (icone != null && icone.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                bool naPasta = pasta != null && Util.Dentro(icone, pasta);
                if (naPasta) AddChave(fracas, Path.GetFileNameWithoutExtension(icone));
            }
            // nome que outro programa instalado também tem (ex.: duas versões do Python) não é prova de nada
            var nomesOutros = new HashSet<string>(outros.SelectMany(o => new[] { Util.Normalizar(LimparNome(o.Nome)), Util.Normalizar(Regex.Replace(o.Nome, @"\(.*?\)", " ")) }));
            foreach (var f in fortes.ToList())
                if (nomesOutros.Contains(f)) { fortes.Remove(f); fracas.Add(f); }
            foreach (var f in fortes) fracas.Remove(f);
            // o editor não pode ser tratado como nome do programa, a não ser que seja igual ao nome
            foreach (var e in editor.ToList()) if (fracas.Contains(e)) fracas.Remove(e);
        }

        void DescobrirPasta()
        {
            string cand = Util.NormalizarPasta(Util.LimparCaminho(p.PastaInstalacao));
            bool inferida = false;
            if (cand == null)
            {
                string ic = Util.LimparCaminho(p.Icone);
                if (ic != null && ic.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { cand = PastaDeExe(ic); inferida = cand != null; }
            }
            if (cand == null && !p.EhMsi)
            {
                string exe, args;
                Util.SepararComando(p.ComandoDesinstalar, out exe, out args);
                if (exe != null && Path.IsPathRooted(exe)) { cand = PastaDeExe(exe); inferida = cand != null; }
            }
            if (cand == null) return;

            if (Protegido(cand))
            {
                Avisos.Add("A pasta de instalação registrada (" + cand + ") é uma pasta do sistema e foi ignorada.");
                return;
            }
            var dono = OutroDentro(cand);
            if (dono != null)
            {
                Avisos.Add("A pasta " + cand + " não será sugerida porque contém outro programa instalado (" + dono + ").");
                return;
            }
            string pai = Path.GetDirectoryName(cand);
            bool paiPadrao = pai != null && (Igual(pai, pf) || Igual(pai, pf86) || Igual(pai, progsUsuario));
            int nivel = cand.Count(c => c == '\\');
            bool nomeBate = CasarNome(Path.GetFileName(cand)) > 0;
            // pasta direto na raiz do disco (ex.: D:\Games) só vale se tiver o nome do programa
            if (nivel < 2 && !nomeBate)
            {
                Avisos.Add("A pasta registrada (" + cand + ") fica na raiz do disco e não tem o nome do programa; confira à mão o que é dele lá dentro.");
                return;
            }
            pasta = cand;
            // registrada pelo próprio instalador e não rasa, ou com o nome do programa, ou direto em Arquivos de Programas
            pastaSegura = (!inferida && nivel >= 2) || paiPadrao || nomeBate;
        }

        string PastaDeExe(string exe)
        {
            string d = Util.NormalizarPasta(Path.GetDirectoryName(exe));
            if (d == null) return null;
            if (Util.Dentro(d, win) || Util.Dentro(d, Util.NormalizarPasta(Path.GetTempPath()))) return null;
            if (d.IndexOf("\\Package Cache", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            if (d.IndexOf("\\Installer", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            string folha = Path.GetFileName(d).ToLowerInvariant();
            if (Regex.IsMatch(folha, @"^(_?uninst\w*|uninstall\w*|bin|bin64|bin32|x64|x86|program)$"))
                d = Path.GetDirectoryName(d);
            if (d == null || Protegido(d)) return null;
            if (pd != null && Util.Dentro(d, pd) && Regex.IsMatch(Path.GetFileName(d), @"^\{.*\}$")) return null;
            return d;
        }

        static bool Igual(string a, string b) { return a != null && b != null && a.Equals(b, StringComparison.OrdinalIgnoreCase); }

        // Um caminho é protegido se for (ou contiver) uma pasta do sistema/raiz ou for raso demais.
        bool Protegido(string caminho)
        {
            if (caminho == null) return true;
            string c = caminho.TrimEnd('\\');
            if (c.Length <= 3 || c.Count(x => x == '\\') < 1) return true;
            foreach (var pr in protegidas) if (Util.Dentro(pr, c)) return true;
            return false;
        }

        // Devolve o nome do outro programa instalado cuja pasta fica dentro de "caminho".
        string OutroDentro(string caminho)
        {
            foreach (var o in outros)
            {
                string po = Util.NormalizarPasta(Util.LimparCaminho(o.PastaInstalacao));
                if (po != null && po.Length > 3 && Util.Dentro(po, caminho)) return o.Nome;
            }
            return null;
        }

        // 2 = nome bate com o nome do programa; 1 = bate com variação; 0 = não bate
        int CasarNome(string nome)
        {
            string n = Util.Normalizar(nome);
            if (n.Length < 3) return 0;
            if (fortes.Contains(n)) return 2;
            if (fracas.Contains(n)) return 1;
            foreach (var k in fortes.Concat(fracas))
                if (k.Length >= 5 && n.StartsWith(k) && n.Substring(k.Length).All(char.IsDigit)) return 1;
            return 0;
        }

        bool EhEditor(string nome) { return editor.Contains(Util.Normalizar(nome)); }

        bool EditorSoDele(string nome) { return !editoresOutros.Contains(Util.Normalizar(nome)); }

        bool NaPasta(string caminho) { return pasta != null && pastaSegura && Util.Dentro(caminho, pasta); }

        // ---------- execução ----------

        public List<Resto> Executar()
        {
            if (pasta != null && Directory.Exists(pasta))
                AddPasta(pasta, pastaSegura, pastaSegura ? "Pasta de instalação" : "Pasta de instalação (confira: o nome não bate com o programa)");

            VarrerPastas(pf, false);
            VarrerPastas(pf86, false);
            VarrerPastas(progsUsuario, false);
            VarrerPastas(pd, false);
            VarrerPastas(appdata, false);
            VarrerPastas(local, false);
            VarrerPastas(locallow, false);
            VarrerPastas(docs, true);
            VarrerPastas(menuUsuario, false);
            VarrerPastas(menuComum, false);

            VarrerAtalhos(menuUsuario, true);
            VarrerAtalhos(menuComum, true);
            VarrerAtalhos(desk, false);
            VarrerAtalhos(deskComum, false);

            if (p.ChaveAindaExiste())
                AddChave(p.Hive, p.CaminhoChave, chaveSegura,
                    chaveSegura ? "Registro de desinstalação que ficou para trás" : "O programa ainda consta como instalado");

            VarrerRegistro(RegistryHive.CurrentUser, "Software");
            VarrerRegistro(RegistryHive.CurrentUser, @"Software\WOW6432Node");
            VarrerRegistro(RegistryHive.CurrentUser, @"Software\AppDataLow\Software");
            VarrerRegistro(RegistryHive.LocalMachine, "SOFTWARE");
            VarrerRegistro(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node");

            VarrerAppPaths();
            VarrerInicializacao();
            VarrerServicos();
            VarrerTarefas();
            VarrerFirewall();

            // tira itens que já estão dentro de uma pasta/chave sugerida como segura
            var pais = res.Where(r => r.Seguro && (r.Tipo == TipoResto.Pasta || r.Tipo == TipoResto.ChaveRegistro)).ToList();
            res.RemoveAll(r => pais.Any(pai => pai != r && pai.Tipo == (r.Tipo == TipoResto.Arquivo ? TipoResto.Pasta : r.Tipo)
                && (r.Tipo == TipoResto.Pasta || r.Tipo == TipoResto.Arquivo ? Filho(r.Caminho, pai.Caminho)
                    : r.Tipo == TipoResto.ChaveRegistro && r.Hive == pai.Hive && Filho(r.SubChave, pai.SubChave))));
            return res;
        }

        static bool Filho(string c, string pai) { return c != null && pai != null && !c.Equals(pai, StringComparison.OrdinalIgnoreCase) && Util.Dentro(c, pai); }

        void Add(Resto r)
        {
            string id = r.Tipo + "|" + r.Exibicao;
            if (!vistos.Add(id)) return;
            res.Add(r);
        }

        void AddPasta(string caminho, bool seguro, string motivo)
        {
            caminho = Util.NormalizarPasta(caminho);
            if (caminho == null || Protegido(caminho)) return;
            var dono = OutroDentro(caminho);
            if (dono != null)
            {
                Avisos.Add("Ignorada: " + caminho + " (contém outro programa instalado: " + dono + ").");
                return;
            }
            Add(new Resto { Tipo = TipoResto.Pasta, Caminho = caminho, Exibicao = caminho, Seguro = seguro, Motivo = motivo });
        }

        void AddArquivo(string caminho, bool seguro, string motivo)
        {
            Add(new Resto { Tipo = TipoResto.Arquivo, Caminho = caminho, Exibicao = caminho, Seguro = seguro, Motivo = motivo });
        }

        void AddChave(RegistryHive h, string sub, bool seguro, string motivo)
        {
            if (sub.Count(c => c == '\\') < 1) return;
            Add(new Resto { Tipo = TipoResto.ChaveRegistro, Hive = h, SubChave = sub, Exibicao = Util.NomeHive(h) + "\\" + sub, Seguro = seguro, Motivo = motivo });
        }

        void AddValor(RegistryHive h, string sub, string valor, bool seguro, string motivo)
        {
            Add(new Resto { Tipo = TipoResto.ValorRegistro, Hive = h, SubChave = sub, NomeValor = valor, Exibicao = Util.NomeHive(h) + "\\" + sub + "  →  " + valor, Seguro = seguro, Motivo = motivo });
        }

        static string[] Subpastas(string d)
        {
            try { return Directory.GetDirectories(d); } catch { return new string[0]; }
        }

        static string[] Arquivos(string d, string filtro)
        {
            try { return Directory.GetFiles(d, filtro); } catch { return new string[0]; }
        }

        static bool EhLink(string d)
        {
            try { return (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0; } catch { return true; }
        }

        void VarrerPastas(string raiz, bool raizFraca)
        {
            if (raiz == null || !Directory.Exists(raiz)) return;
            foreach (var d in Subpastas(raiz))
            {
                if (EhLink(d)) continue;
                string nome = Path.GetFileName(d);
                int c = CasarNome(nome);
                if (c > 0)
                {
                    AddPasta(d, c == 2 && !raizFraca, c == 2 ? "Nome da pasta igual ao do programa" : "Nome da pasta parecido com o do programa");
                    continue;
                }
                if (!EhEditor(nome)) continue;

                var filhos = Subpastas(d);
                int casados = 0;
                foreach (var f in filhos)
                {
                    if (EhLink(f)) continue;
                    if (CasarNome(Path.GetFileName(f)) > 0) { AddPasta(f, !raizFraca, "Pasta do programa dentro da pasta do editor"); casados++; }
                }
                if (!EditorSoDele(nome)) continue;
                bool semArquivos = Arquivos(d, "*").Length == 0;
                if (casados == filhos.Length && semArquivos)
                    AddPasta(d, !raizFraca, filhos.Length == 0 ? "Pasta vazia do editor" : "Pasta do editor (ficaria vazia)");
                else
                    AddPasta(d, false, "Pasta do editor; nenhum outro programa dele está instalado");
            }
        }

        static IEnumerable<string> ArquivosRecursivo(string raiz, string filtro, int profundidade)
        {
            var r = new List<string>();
            if (raiz == null || !Directory.Exists(raiz)) return r;
            r.AddRange(Arquivos(raiz, filtro));
            if (profundidade > 0)
                foreach (var d in Subpastas(raiz))
                    if (!EhLink(d)) r.AddRange(ArquivosRecursivo(d, filtro, profundidade - 1));
            return r;
        }

        static object shell;

        static string AlvoAtalho(string lnk)
        {
            try
            {
                if (shell == null) shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                object sc = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                string t = sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
                Marshal.ReleaseComObject(sc);
                return string.IsNullOrWhiteSpace(t) ? null : t;
            }
            catch { return null; }
        }

        void VarrerAtalhos(string raiz, bool recursivo)
        {
            foreach (var lnk in ArquivosRecursivo(raiz, "*.lnk", recursivo ? 6 : 0))
            {
                string alvo = AlvoAtalho(lnk);
                if (alvo != null && NaPasta(alvo))
                {
                    AddArquivo(lnk, true, "Atalho para a pasta do programa");
                    continue;
                }
                int c = CasarNome(Path.GetFileNameWithoutExtension(lnk));
                if (c == 0) continue;
                bool quebrado = alvo != null && !File.Exists(alvo) && !Directory.Exists(alvo);
                if (quebrado) AddArquivo(lnk, true, "Atalho quebrado com o nome do programa");
                else if (alvo == null || !Util.Dentro(alvo, win)) AddArquivo(lnk, false, "Atalho com o nome do programa");
            }
        }

        void VarrerRegistro(RegistryHive h, string raiz)
        {
            using (var k = Util.Abrir(h, raiz))
            {
                if (k == null) return;
                string[] nomes;
                try { nomes = k.GetSubKeyNames(); } catch { return; }
                foreach (string nome in nomes)
                {
                    if (RegProtegidos.Contains(nome)) continue;
                    string sub = raiz + "\\" + nome;
                    int c = CasarNome(nome);
                    if (c > 0)
                    {
                        AddChave(h, sub, c == 2, c == 2 ? "Chave com o nome do programa" : "Chave com nome parecido com o do programa");
                        continue;
                    }
                    if (!EhEditor(nome)) continue;
                    try
                    {
                        using (var ke = k.OpenSubKey(nome))
                        {
                            if (ke == null) continue;
                            var filhos = ke.GetSubKeyNames();
                            int casados = 0;
                            foreach (var f in filhos)
                                if (CasarNome(f) > 0) { AddChave(h, sub + "\\" + f, true, "Chave do programa dentro da chave do editor"); casados++; }
                            if (!EditorSoDele(nome)) continue;
                            if (casados == filhos.Length && ke.ValueCount == 0)
                                AddChave(h, sub, true, filhos.Length == 0 ? "Chave vazia do editor" : "Chave do editor (ficaria vazia)");
                            else
                                AddChave(h, sub, false, "Chave do editor; nenhum outro programa dele está instalado");
                        }
                    }
                    catch { }
                }
            }
        }

        void VarrerAppPaths()
        {
            var raizes = new[] {
                new { H = RegistryHive.LocalMachine, S = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths" },
                new { H = RegistryHive.LocalMachine, S = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths" },
                new { H = RegistryHive.CurrentUser, S = @"Software\Microsoft\Windows\CurrentVersion\App Paths" } };
            foreach (var r in raizes)
                using (var k = Util.Abrir(r.H, r.S))
                {
                    if (k == null) continue;
                    foreach (var nome in k.GetSubKeyNames())
                        try
                        {
                            using (var s = k.OpenSubKey(nome))
                            {
                                string alvo = s == null ? null : Util.LimparCaminho(Util.Texto(s, ""));
                                if (alvo != null && NaPasta(alvo)) AddChave(r.H, r.S + "\\" + nome, true, "Atalho de execução (App Paths) para a pasta do programa");
                                else if (CasarNome(Path.GetFileNameWithoutExtension(nome)) == 2 && alvo != null && !File.Exists(alvo))
                                    AddChave(r.H, r.S + "\\" + nome, true, "App Paths apontando para arquivo que não existe mais");
                            }
                        }
                        catch { }
                }
        }

        void VarrerInicializacao()
        {
            var raizes = new[] {
                new { H = RegistryHive.CurrentUser, S = @"Software\Microsoft\Windows\CurrentVersion\Run" },
                new { H = RegistryHive.CurrentUser, S = @"Software\Microsoft\Windows\CurrentVersion\RunOnce" },
                new { H = RegistryHive.LocalMachine, S = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run" },
                new { H = RegistryHive.LocalMachine, S = @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce" },
                new { H = RegistryHive.LocalMachine, S = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" },
                new { H = RegistryHive.LocalMachine, S = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce" } };
            var removidos = new List<string>();
            foreach (var r in raizes)
                using (var k = Util.Abrir(r.H, r.S))
                {
                    if (k == null) continue;
                    foreach (var v in k.GetValueNames())
                    {
                        string dado = Util.Texto(k, v);
                        if (dado == null) continue;
                        string exe, args;
                        Util.SepararComando(dado, out exe, out args);
                        if (exe != null && NaPasta(exe)) { AddValor(r.H, r.S, v, true, "Inicia com o Windows a partir da pasta do programa"); removidos.Add(v); }
                        else if (CasarNome(v) > 0 && exe != null && !Util.Dentro(exe, win))
                        {
                            bool sumiu = Path.IsPathRooted(exe) && !File.Exists(exe);
                            AddValor(r.H, r.S, v, sumiu, sumiu ? "Inicialização apontando para arquivo que não existe mais" : "Inicialização com o nome do programa");
                            if (sumiu) removidos.Add(v);
                        }
                    }
                }
            // flags de "ativado/desativado" do Gerenciador de Tarefas
            if (removidos.Count == 0) return;
            foreach (var h in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var s in new[] { @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32" })
                    using (var k = Util.Abrir(h, s))
                    {
                        if (k == null) continue;
                        foreach (var v in k.GetValueNames())
                            if (removidos.Contains(v, StringComparer.OrdinalIgnoreCase)) AddValor(h, s, v, true, "Marca de ativação da inicialização removida");
                    }
        }

        void VarrerServicos()
        {
            const string raiz = @"SYSTEM\CurrentControlSet\Services";
            using (var s = Util.Abrir(RegistryHive.LocalMachine, raiz))
            {
                if (s == null) return;
                foreach (var nome in s.GetSubKeyNames())
                    try
                    {
                        using (var k = s.OpenSubKey(nome))
                        {
                            if (k == null) continue;
                            string ip = Util.Texto(k, "ImagePath");
                            if (ip == null) continue;
                            ip = ip.Replace(@"\??\", "");
                            if (ip.StartsWith(@"\SystemRoot", StringComparison.OrdinalIgnoreCase) || ip.StartsWith("system32", StringComparison.OrdinalIgnoreCase)) continue;
                            string exe, args;
                            Util.SepararComando(ip, out exe, out args);
                            if (exe == null || Util.Dentro(exe, win)) continue;
                            string exib = Util.Texto(k, "DisplayName") ?? nome;
                            if (exib.StartsWith("@")) exib = nome;
                            var r = new Resto { Tipo = TipoResto.Servico, Caminho = nome, Exibicao = exib + "  (" + nome + ")  →  " + exe };
                            if (NaPasta(exe)) { r.Seguro = true; r.Motivo = "Serviço roda a partir da pasta do programa"; Add(r); }
                            else if (CasarNome(nome) == 2 || CasarNome(exib) == 2)
                            {
                                bool sumiu = Path.IsPathRooted(exe) && !File.Exists(exe);
                                r.Seguro = sumiu;
                                r.Motivo = sumiu ? "Serviço com o nome do programa e executável inexistente" : "Serviço com o nome do programa";
                                Add(r);
                            }
                        }
                    }
                    catch { }
            }
        }

        void VarrerTarefas()
        {
            string dir = Path.Combine(Environment.SystemDirectory, "Tasks");
            foreach (var arq in ArquivosRecursivo(dir, "*", 8))
            {
                string rel = arq.Substring(dir.Length);
                if (rel.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase)) continue;
                string xml;
                try { xml = Environment.ExpandEnvironmentVariables(File.ReadAllText(arq)); } catch { continue; }
                var m = Regex.Match(xml, @"<Command>\s*""?([^<""]+)""?\s*</Command>", RegexOptions.IgnoreCase);
                string cmd = m.Success ? m.Groups[1].Value.Trim() : null;
                var r = new Resto { Tipo = TipoResto.Tarefa, Caminho = rel, Exibicao = "Tarefa " + rel + (cmd != null ? "  →  " + cmd : "") };
                if ((cmd != null && NaPasta(cmd)) || (pastaSegura && pasta != null && xml.IndexOf(pasta + "\\", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    r.Seguro = true; r.Motivo = "Tarefa agendada executa algo da pasta do programa"; Add(r);
                }
                else if (CasarNome(Path.GetFileName(arq)) > 0)
                {
                    bool sumiu = cmd != null && Path.IsPathRooted(cmd) && !File.Exists(cmd);
                    r.Seguro = sumiu;
                    r.Motivo = sumiu ? "Tarefa com o nome do programa e executável inexistente" : "Tarefa com o nome do programa";
                    Add(r);
                }
            }
        }

        void VarrerFirewall()
        {
            if (pasta == null || !pastaSegura) return;
            const string sub = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";
            using (var k = Util.Abrir(RegistryHive.LocalMachine, sub))
            {
                if (k == null) return;
                foreach (var v in k.GetValueNames())
                {
                    string d = Util.Texto(k, v);
                    if (d == null) continue;
                    var m = Regex.Match(d, @"\|App=([^|]+)", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    string app = Environment.ExpandEnvironmentVariables(m.Groups[1].Value);
                    if (!NaPasta(app)) continue;
                    var n = Regex.Match(d, @"\|Name=([^|]+)", RegexOptions.IgnoreCase);
                    string nomeRegra = n.Success ? n.Groups[1].Value : v;
                    var dir = Regex.Match(d, @"\|Dir=(\w+)", RegexOptions.IgnoreCase);
                    Add(new Resto
                    {
                        Tipo = TipoResto.RegraFirewall, Caminho = v, Hive = RegistryHive.LocalMachine, SubChave = sub, NomeValor = v,
                        Exibicao = "Firewall: " + nomeRegra + (dir.Success ? " (" + (dir.Groups[1].Value == "In" ? "entrada" : "saída") + ")" : "") + "  →  " + app,
                        Seguro = true, Motivo = "Regra do firewall para programa da pasta removida"
                    });
                }
            }
        }
    }
}
