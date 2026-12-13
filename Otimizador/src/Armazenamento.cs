using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace Otimizador
{
    partial class Analisador
    {
        static readonly string LetraSistema = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)).Substring(0, 1).ToUpperInvariant();
        const long GB = 1024L * 1024 * 1024;
        const long MB = 1024L * 1024;

        // discos físicos já lidos (usados também pelo TRIM)
        readonly List<DiscoFisico> discos = new List<DiscoFisico>();
        readonly Dictionary<string, Achado> achadoDisco = new Dictionary<string, Achado>();

        class DiscoFisico
        {
            public string Id, Nome, Tipo, Barramento;
            public int Saude;
            public long Tamanho;
            public List<char> Letras = new List<char>();
            public int Desgaste = -1, Temperatura = -1, Horas = -1;
            public long ErrosLeitura = -1;
            public bool Ssd { get { return Tipo == "SSD"; } }
            public bool Hd { get { return Tipo == "HD"; } }
        }

        void EspacoLivre()
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize < 8 * GB) continue;
                string letra = d.Name.Substring(0, 1).ToUpperInvariant();
                bool sistema = letra == LetraSistema;
                double livre = (double)d.AvailableFreeSpace / d.TotalSize;
                long livreB = d.AvailableFreeSpace;
                Nivel n = Nivel.Ok;
                if (livre < 0.10 || (sistema && livreB < 15 * GB)) n = Nivel.Critico;
                else if (livre < 0.20 || (sistema && livreB < 30 * GB)) n = Nivel.Atencao;

                string rotulo = string.IsNullOrEmpty(d.VolumeLabel) ? "" : " (" + d.VolumeLabel + ")";
                var a = Novo(n, "Espaço livre em " + letra + ":" + rotulo,
                    Util.Bytes(livreB) + " livres de " + Util.Bytes(d.TotalSize) + " (" + Util.Pct(livre) + " livre)");
                a.Detalhe = sistema
                    ? "Esta é a unidade do Windows. Com pouco espaço o Windows fica sem lugar para o arquivo de paginação, atualizações e caches, e um SSD quase cheio fica mais lento para gravar. O ideal é manter pelo menos 20% livre."
                    : "Unidade de dados. Abaixo de 10% livre a unidade fica fragmentada (HD) ou mais lenta para gravar (SSD).";
                if (n != Nivel.Ok)
                {
                    a.Passos.Add("Rode a limpeza de arquivos temporários deste app (veja os itens de limpeza abaixo).");
                    a.Passos.Add("Abra Configurações > Sistema > Armazenamento > Recomendações de limpeza e veja o que o Windows sugere apagar.");
                    a.Passos.Add("Desinstale jogos e programas que não usa mais (o Desinstalador também limpa os restos).");
                    a.Passos.Add("Mova Downloads, Vídeos e bibliotecas de jogos para outra unidade com mais espaço.");
                    a.Passos.Add("Ative o Sensor de Armazenamento (Configurações > Sistema > Armazenamento) para o Windows limpar temporários sozinho.");
                    a.Acao = new Acao
                    {
                        Nome = "Abrir Armazenamento",
                        Descricao = "Abre a tela de armazenamento das Configurações.",
                        Automatica = false,
                        Executar = log => { Util.Abrir("ms-settings:storagesense"); return "Configurações abertas."; }
                    };
                }
            }
        }

        void Discos()
        {
            discos.Clear();
            achadoDisco.Clear();
            const string ns = @"root\Microsoft\Windows\Storage";
            var letras = new Dictionary<string, List<char>>();
            foreach (var p in Util.Wmi(ns, "SELECT DriveLetter, DiskNumber FROM MSFT_Partition"))
            {
                object v = p["DriveLetter"];
                char c = v is char ? (char)v : (char)Util.L(v);
                if (c == '\0' || c == ' ') continue;
                string n = Util.S(p["DiskNumber"]);
                if (!letras.ContainsKey(n)) letras[n] = new List<char>();
                letras[n].Add(char.ToUpperInvariant(c));
            }
            foreach (var o in Util.Wmi(ns, "SELECT DeviceId, FriendlyName, MediaType, BusType, HealthStatus, Size, SpindleSpeed FROM MSFT_PhysicalDisk"))
            {
                var d = new DiscoFisico
                {
                    Id = Util.S(o["DeviceId"]),
                    Nome = Util.S(o["FriendlyName"]),
                    Saude = (int)Util.L(o["HealthStatus"]),
                    Tamanho = Util.L(o["Size"])
                };
                long media = Util.L(o["MediaType"]), bus = Util.L(o["BusType"]), rpm = Util.L(o["SpindleSpeed"]);
                d.Tipo = media == 4 ? "SSD" : media == 3 ? "HD" : bus == 17 ? "SSD" : (rpm > 0 && rpm != 0xFFFFFFFF) ? "HD" : "?";
                d.Barramento = bus == 17 ? "NVMe" : bus == 11 ? "SATA" : bus == 7 ? "USB" : bus == 8 ? "RAID" : bus == 10 ? "SAS" : "";
                List<char> l;
                if (letras.TryGetValue(d.Id, out l)) d.Letras = l;
                discos.Add(d);
            }
            LerConfiabilidade();

            foreach (var d in discos.OrderBy(x => x.Id))
            {
                if (d.Barramento == "USB") continue;
                string unidades = d.Letras.Count == 0 ? "sem letra" : string.Join(", ", d.Letras.Select(c => c + ":"));
                bool temSistema = d.Letras.Contains(LetraSistema[0]);
                Nivel n = Nivel.Ok;
                var problemas = new List<string>();
                var info = new StringBuilder();
                info.AppendLine(d.Nome + " — " + (d.Tipo == "?" ? "tipo não informado" : d.Tipo) + (d.Barramento != "" ? " " + d.Barramento : "") + ", " + Util.Bytes(d.Tamanho) + ", unidades: " + unidades);

                if (d.Saude == 1) { n = Pior(n, Nivel.Atencao); problemas.Add("o Windows marca o disco com AVISO de saúde"); }
                if (d.Saude == 2) { n = Pior(n, Nivel.Critico); problemas.Add("o Windows marca o disco como NÃO SAUDÁVEL"); }
                if (d.Desgaste >= 0)
                {
                    info.AppendLine("Desgaste: " + d.Desgaste + "% da vida útil usada.");
                    if (d.Desgaste >= 90) { n = Pior(n, Nivel.Critico); problemas.Add("desgaste de " + d.Desgaste + "% — perto do fim da vida útil"); }
                    else if (d.Desgaste >= 70) { n = Pior(n, Nivel.Atencao); problemas.Add("desgaste de " + d.Desgaste + "%"); }
                }
                if (d.Temperatura > 0)
                {
                    info.AppendLine("Temperatura agora: " + d.Temperatura + " °C.");
                    int lim = d.Hd ? 50 : 70;
                    if (d.Temperatura >= lim) { n = Pior(n, Nivel.Atencao); problemas.Add("temperatura alta (" + d.Temperatura + " °C)"); }
                }
                if (d.Horas > 0) info.AppendLine("Horas ligado: " + d.Horas.ToString("N0") + ".");
                if (d.ErrosLeitura > 0) { n = Pior(n, Nivel.Critico); problemas.Add(d.ErrosLeitura + " erros de leitura não corrigidos"); }
                if (temSistema && d.Hd) { n = Pior(n, Nivel.Atencao); problemas.Add("o Windows está num HD mecânico"); }

                string res = problemas.Count == 0
                    ? (d.Saude == 0 ? "Saudável" : "Sem problemas relatados") + (d.Desgaste >= 0 ? ", desgaste " + d.Desgaste + "%" : "") + (d.Temperatura > 0 ? ", " + d.Temperatura + " °C" : "")
                    : string.Join("; ", problemas);
                var a = Novo(n, "Disco " + d.Id + ": " + d.Nome, res);
                achadoDisco[d.Id] = a;
                a.Detalhe = info.ToString().TrimEnd() + (d.Desgaste < 0 && d.Temperatura <= 0 ? "\nO disco não informou desgaste/temperatura ao Windows (comum em discos SATA mais antigos; o CrystalDiskInfo lê esses dados direto do S.M.A.R.T.)." : "");
                if (d.Saude != 0 || d.Desgaste >= 70 || d.ErrosLeitura > 0)
                {
                    a.Passos.Add("Faça backup agora dos arquivos importantes desta unidade (" + unidades + ").");
                    a.Passos.Add("Confira os dados S.M.A.R.T. com o CrystalDiskInfo (gratuito) para ver setores realocados/pendentes.");
                    a.Passos.Add("Planeje a troca do disco; clone para um novo com Macrium Reflect ou o software do fabricante do SSD.");
                }
                if (d.Temperatura >= (d.Hd ? 50 : 70))
                {
                    a.Passos.Add("Melhore o fluxo de ar no gabinete perto do disco.");
                    if (d.Barramento == "NVMe") a.Passos.Add("Use o dissipador M.2 da placa-mãe (ou um avulso) sobre o SSD NVMe.");
                }
                if (temSistema && d.Hd)
                {
                    a.Passos.Add("A troca que mais acelera o PC: um SSD para o Windows. Um SSD SATA ou NVMe de 500 GB já resolve.");
                    a.Passos.Add("Clone o disco atual para o SSD (Macrium Reflect Free ou o software do fabricante) e dê boot pelo SSD.");
                    a.Passos.Add("Deixe o HD só para arquivos grandes (vídeos, backups).");
                }
            }
        }

        void LerConfiabilidade()
        {
            string saida = Util.PowerShell(
                "Get-PhysicalDisk | ForEach-Object { $r = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue; " +
                "'{0}|{1}|{2}|{3}|{4}' -f $_.DeviceId,$r.Wear,$r.Temperature,$r.PowerOnHours,$r.ReadErrorsUncorrected }", 30000);
            foreach (var linha in saida.Split('\n'))
            {
                var p = linha.Trim().Split('|');
                if (p.Length < 5) continue;
                var d = discos.FirstOrDefault(x => x.Id == p[0]);
                if (d == null) continue;
                int v;
                // Wear 0 com temperatura 0 normalmente quer dizer "não informado"
                if (int.TryParse(p[1], out v) && v > 0 && v <= 100) d.Desgaste = v;
                if (int.TryParse(p[2], out v) && v > 0 && v < 120) d.Temperatura = v;
                if (int.TryParse(p[3], out v) && v > 0) d.Horas = v;
                long e;
                if (long.TryParse(p[4], out e)) d.ErrosLeitura = e;
                if (d.Ssd && d.Desgaste < 0 && int.TryParse(p[1], out v) && v == 0 && d.Temperatura > 0) d.Desgaste = 0;
            }
        }

        void Trim()
        {
            if (!discos.Any(d => d.Ssd)) return; // sem SSD, TRIM não importa
            object v = Util.Reg(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "DisableDeleteNotification");
            bool desligado = v != null && Util.L(v) == 1;
            if (!desligado)
            {
                Novo(Nivel.Ok, "TRIM do SSD", "Ativado");
                return;
            }
            var a = Novo(Nivel.Atencao, "TRIM do SSD", "Desativado");
            a.Detalhe = "Sem TRIM o SSD não sabe quais blocos foram apagados e vai ficando mais lento para gravar com o tempo.";
            a.Passos.Add("Use \"Corrigir agora\" (roda: fsutil behavior set DisableDeleteNotify 0).");
            a.Passos.Add("Depois abra \"Desfragmentar e Otimizar Unidades\" e clique em Otimizar no SSD para fazer um TRIM completo.");
            a.Acao = new Acao
            {
                Nome = "Ativar TRIM",
                Descricao = "Liga o TRIM para SSDs (fsutil behavior set DisableDeleteNotify 0).",
                Padrao = true,
                MudaConfig = true,
                Executar = log =>
                {
                    int c;
                    string s = Util.Rodar("fsutil.exe", "behavior set DisableDeleteNotify 0", 30000, out c);
                    log(s.Trim());
                    return c == 0 ? "TRIM ativado." : "Falhou (código " + c + ").";
                }
            };
        }

        // ---------- limpeza ----------

        class GrupoLimpeza
        {
            public string Nome, Obs;
            public List<string> Pastas = new List<string>();
            public List<string> Arquivos = new List<string>();
            public int DiasMin;
            public bool Padrao;
            public long Tamanho;
            public int Qtd;
        }

        static List<GrupoLimpeza> GruposLimpeza()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string comum = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var g = new List<GrupoLimpeza>();

            var temp = new GrupoLimpeza { Nome = "Arquivos temporários", DiasMin = 1, Padrao = true, Obs = "Sobras de instaladores e programas. Arquivos de menos de 1 dia e os que estão em uso são mantidos." };
            temp.Pastas.Add(Path.GetTempPath());
            temp.Pastas.Add(Path.Combine(win, "Temp"));
            g.Add(temp);

            var wu = new GrupoLimpeza { Nome = "Cache do Windows Update", DiasMin = 3, Padrao = true, Obs = "Instaladores de atualizações já baixados. Se precisar, o Windows baixa de novo." };
            wu.Pastas.Add(Path.Combine(win, @"SoftwareDistribution\Download"));
            g.Add(wu);

            var wer = new GrupoLimpeza { Nome = "Relatórios de erro do Windows", DiasMin = 0, Padrao = true, Obs = "Relatórios de programas que travaram, já enviados ou não; só ocupam espaço." };
            wer.Pastas.Add(Path.Combine(comum, @"Microsoft\Windows\WER\ReportArchive"));
            wer.Pastas.Add(Path.Combine(comum, @"Microsoft\Windows\WER\ReportQueue"));
            wer.Pastas.Add(Path.Combine(comum, @"Microsoft\Windows\WER\Temp"));
            wer.Pastas.Add(Path.Combine(local, @"Microsoft\Windows\WER"));
            wer.Pastas.Add(Path.Combine(local, "CrashDumps"));
            g.Add(wer);

            var nav = new GrupoLimpeza { Nome = "Cache dos navegadores", DiasMin = 0, Padrao = false, Obs = "Imagens e scripts de sites guardados. Não apaga senhas, histórico nem logins, mas os sites carregam um pouco mais devagar na primeira visita. Feche o navegador antes para limpar tudo." };
            foreach (var raiz in new[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data" })
            {
                string ud = Path.Combine(local, raiz);
                if (!Directory.Exists(ud)) continue;
                try
                {
                    foreach (var perfil in Directory.GetDirectories(ud))
                    {
                        string n = Path.GetFileName(perfil);
                        if (n != "Default" && !n.StartsWith("Profile ")) continue;
                        nav.Pastas.Add(Path.Combine(perfil, @"Cache\Cache_Data"));
                        nav.Pastas.Add(Path.Combine(perfil, "Code Cache"));
                        nav.Pastas.Add(Path.Combine(perfil, "GPUCache"));
                    }
                }
                catch { }
            }
            string ff = Path.Combine(local, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ff))
                try { foreach (var p in Directory.GetDirectories(ff)) nav.Pastas.Add(Path.Combine(p, "cache2")); } catch { }
            g.Add(nav);

            var dump = new GrupoLimpeza { Nome = "Despejos de memória de telas azuis", DiasMin = 0, Padrao = false, Obs = "Arquivos gravados quando o Windows travou com tela azul. Se você está investigando travamentos (ou testando overclock), guarde-os: servem para descobrir a causa no WinDbg/BlueScreenView." };
            dump.Pastas.Add(Path.Combine(win, "Minidump"));
            dump.Pastas.Add(Path.Combine(win, "LiveKernelReports"));
            dump.Arquivos.Add(Path.Combine(win, "MEMORY.DMP"));
            g.Add(dump);
            return g;
        }

        void Limpezas()
        {
            var pequenos = new List<string>();
            foreach (var g in GruposLimpeza())
            {
                foreach (var p in g.Pastas.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    int q;
                    g.Tamanho += Util.TamanhoPasta(p, g.DiasMin, out q);
                    g.Qtd += q;
                }
                foreach (var f in g.Arquivos)
                    try { if (File.Exists(f)) { g.Tamanho += new FileInfo(f).Length; g.Qtd++; } } catch { }

                if (g.Tamanho < 200 * MB) { pequenos.Add(g.Nome + ": " + Util.Bytes(g.Tamanho)); continue; }

                var grupo = g;
                var a = Novo(g.Tamanho >= 5 * GB ? Nivel.Atencao : Nivel.Info, g.Nome, Util.Bytes(g.Tamanho) + " em " + g.Qtd.ToString("N0") + " arquivos podem ser apagados");
                a.Detalhe = g.Obs + "\n\nPastas:\n" + string.Join("\n", g.Pastas.Where(Directory.Exists).Concat(g.Arquivos.Where(File.Exists)).Distinct(StringComparer.OrdinalIgnoreCase).Take(12));
                a.Passos.Add("Use \"Corrigir agora\" para apagar (arquivos em uso são pulados sem erro).");
                a.Passos.Add("Para manter limpo sozinho: ative o Sensor de Armazenamento em Configurações > Sistema > Armazenamento.");
                a.Acao = new Acao
                {
                    Nome = "Limpar " + g.Nome.ToLowerInvariant(),
                    Descricao = "Apaga " + Util.Bytes(g.Tamanho) + " de " + g.Nome.ToLowerInvariant() + ". " + g.Obs,
                    Padrao = g.Padrao,
                    Executar = log => ExecutarLimpeza(grupo, log)
                };
            }
            if (pequenos.Count > 0)
            {
                var a = Novo(Nivel.Ok, "Arquivos temporários e caches", "Pouca coisa para limpar");
                a.Detalhe = string.Join("\n", pequenos);
            }
        }

        static string ExecutarLimpeza(GrupoLimpeza g, Action<string> log)
        {
            int apagados = 0, emUso = 0;
            long total = 0;
            foreach (var p in g.Pastas.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(p)) continue;
                long l = Util.LimparPasta(p, g.DiasMin, ref apagados, ref emUso);
                total += l;
                if (l > 0) log(p + ": " + Util.Bytes(l));
            }
            foreach (var f in g.Arquivos)
                try { if (File.Exists(f)) { long t = new FileInfo(f).Length; File.Delete(f); total += t; apagados++; log(f + ": " + Util.Bytes(t)); } }
                catch { emUso++; }
            return Util.Bytes(total) + " liberados (" + apagados.ToString("N0") + " arquivos" + (emUso > 0 ? ", " + emUso.ToString("N0") + " em uso foram mantidos" : "") + ").";
        }

        void Lixeira()
        {
            var info = new Util.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Util.SHQUERYRBINFO)) };
            if (Util.SHQueryRecycleBin(null, ref info) != 0) return;
            if (info.i64Size < 1 * GB)
            {
                if (info.i64Size > 0) Novo(Nivel.Ok, "Lixeira", Util.Bytes(info.i64Size) + " em " + info.i64NumItems + " itens");
                return;
            }
            var a = Novo(Nivel.Info, "Lixeira", Util.Bytes(info.i64Size) + " em " + info.i64NumItems.ToString("N0") + " itens");
            a.Detalhe = "Arquivos na Lixeira continuam ocupando espaço até ela ser esvaziada.";
            a.Passos.Add("Abra a Lixeira e confira se não há nada que queira recuperar.");
            a.Passos.Add("Esvazie a Lixeira (ou use \"Corrigir agora\").");
            a.Acao = new Acao
            {
                Nome = "Esvaziar a Lixeira",
                Descricao = "Apaga definitivamente os " + info.i64NumItems.ToString("N0") + " itens da Lixeira (" + Util.Bytes(info.i64Size) + "). Não dá para desfazer.",
                Padrao = false,
                Executar = log =>
                {
                    // SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND
                    int r = Util.SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);
                    return r == 0 ? "Lixeira esvaziada." : "Falhou (código 0x" + r.ToString("X") + ").";
                }
            };
        }

        void Hibernacao()
        {
            object v = Util.Reg(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled");
            if (v == null || Util.L(v) != 1) return;
            string hib = LetraSistema + @":\hiberfil.sys";
            long tam = 0;
            try { if (File.Exists(hib)) tam = new FileInfo(hib).Length; } catch { }
            if (tam < 2 * GB) return;
            var drive = new DriveInfo(LetraSistema);
            bool apertado = drive.IsReady && (drive.AvailableFreeSpace < 30 * GB || (double)drive.AvailableFreeSpace / drive.TotalSize < 0.2);
            if (!apertado) return; // só vale a pena mexer se falta espaço

            bool notebook = System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery;
            var a = Novo(Nivel.Info, "Arquivo de hibernação", "hiberfil.sys ocupa " + Util.Bytes(tam) + " em " + LetraSistema + ":");
            a.Detalhe = "O Windows reserva esse arquivo para hibernar e para a Inicialização Rápida. Num " + (notebook ? "notebook a hibernação é útil para não perder o trabalho quando a bateria acaba." : "desktop que você desliga normalmente, dá para liberar esse espaço.") +
                "\nDesligar a hibernação também desliga a Inicialização Rápida: o boot do zero fica um pouco mais lento, mas cada desligamento passa a ser um reinício completo.";
            a.Passos.Add("Se não usa hibernar, use \"Corrigir agora\" (roda: powercfg /h off).");
            a.Passos.Add("Para voltar, abra o Prompt como administrador e rode: powercfg /h on");
            a.Acao = new Acao
            {
                Nome = "Desligar hibernação",
                Descricao = "Roda powercfg /h off e libera " + Util.Bytes(tam) + ". Para voltar: powercfg /h on.",
                Padrao = false,
                MudaConfig = true,
                Executar = log =>
                {
                    int c;
                    string s = Util.Rodar("powercfg.exe", "/h off", 30000, out c);
                    if (s.Trim() != "") log(s.Trim());
                    return c == 0 ? "Hibernação desligada." : "Falhou (código " + c + ").";
                }
            };
        }
    }
}
