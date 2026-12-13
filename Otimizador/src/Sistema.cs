using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Xml;
using Microsoft.Win32;

namespace Otimizador
{
    partial class Analisador
    {
        class ItemInicio { public string Nome, Comando, Origem; }

        static bool Aprovado(RegistryHive hive, string sub, string nome)
        {
            // Mesmo lugar onde o Gerenciador de Tarefas guarda "Desabilitado": 1º byte ímpar = desligado
            var v = Util.Reg(hive, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" + sub, nome) as byte[];
            return v == null || v.Length == 0 || (v[0] & 1) == 0;
        }

        static List<ItemInicio> ItensInicio()
        {
            var r = new List<ItemInicio>();
            var chaves = new[]
            {
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Registry64, "Run", "Registro do usuário"),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, "Run", "Registro (todos os usuários)"),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32, "Run32", "Registro (todos, 32 bits)"),
            };
            foreach (var c in chaves)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(c.Item1, c.Item2))
                    using (var k = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                    {
                        if (k == null) continue;
                        foreach (var n in k.GetValueNames())
                        {
                            if (n == "") continue;
                            if (!Aprovado(c.Item1, c.Item3, n)) continue;
                            r.Add(new ItemInicio { Nome = n, Comando = Util.S(k.GetValue(n)), Origem = c.Item4 });
                        }
                    }
                }
                catch { }
            }
            var pastas = new[]
            {
                Tuple.Create(Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, "Pasta Inicializar"),
                Tuple.Create(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, "Pasta Inicializar (todos)"),
            };
            foreach (var p in pastas)
            {
                try
                {
                    if (!Directory.Exists(p.Item1)) continue;
                    foreach (var f in Directory.GetFiles(p.Item1))
                    {
                        string n = Path.GetFileName(f);
                        if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!Aprovado(p.Item2, "StartupFolder", n)) continue;
                        r.Add(new ItemInicio { Nome = Path.GetFileNameWithoutExtension(f), Comando = f, Origem = p.Item3 });
                    }
                }
                catch { }
            }
            return r;
        }

        void ProgramasInicio()
        {
            var itens = ItensInicio();
            Nivel n = itens.Count >= 15 ? Nivel.Atencao : itens.Count >= 8 ? Nivel.Info : Nivel.Ok;
            var a = Novo(n, "Programas que abrem com o Windows", itens.Count + " ativos");
            a.Detalhe = "Cada programa da inicialização atrasa o boot e fica ocupando memória e CPU em segundo plano." +
                (itens.Count > 0 ? "\n\n" + string.Join("\n", itens.Select(i => "  " + i.Nome + "  [" + i.Origem + "]")) : "");
            a.Passos.Add("Abra Configurações > Aplicativos > Inicialização (ou Gerenciador de Tarefas > Aplicativos de inicialização).");
            a.Passos.Add("Desligue o que você não precisa logo ao ligar o PC: launchers de jogos (Steam, Epic, EA), Discord, Spotify, atualizadores, OneDrive se não usa.");
            a.Passos.Add("Mantenha ligados: antivírus, drivers de áudio/vídeo/touchpad e programas que você usa sempre.");
            a.Passos.Add("Na dúvida sobre um item, pesquise o nome dele antes de desligar. Desligar não desinstala; dá para religar depois.");
            a.Acao = new Acao
            {
                Nome = "Abrir aplicativos de inicialização",
                Descricao = "Abre a tela de aplicativos de inicialização das Configurações.",
                Automatica = false,
                Executar = log => { Util.Abrir("ms-settings:startupapps"); return "Configurações abertas."; }
            };
        }

        static List<EventRecord> Eventos(string log, string xpath, int max)
        {
            var r = new List<EventRecord>();
            var q = new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true };
            using (var leitor = new EventLogReader(q))
            {
                EventRecord e;
                while (r.Count < max && (e = leitor.ReadEvent()) != null) r.Add(e);
            }
            return r;
        }

        static string Dado(EventRecord e, string nome)
        {
            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(e.ToXml());
                foreach (XmlNode n in doc.GetElementsByTagName("Data"))
                    if (n.Attributes != null && n.Attributes["Name"] != null && n.Attributes["Name"].Value == nome) return n.InnerText;
            }
            catch { }
            return null;
        }

        static string Descricao(EventRecord e)
        {
            string d = null;
            try { d = e.FormatDescription(); } catch { }
            if (string.IsNullOrEmpty(d)) return "(evento " + e.Id + ")";
            d = d.Replace("\r", "").Split('\n')[0].Trim();
            return d.Length > 160 ? d.Substring(0, 160) + "…" : d;
        }

        static string Data(EventRecord e)
        {
            return e.TimeCreated.HasValue ? e.TimeCreated.Value.ToString("dd/MM HH:mm") : "?";
        }

        const string Ultimos30Dias = "TimeCreated[timediff(@SystemTime) <= 2592000000]";

        void TempoBoot()
        {
            var ev = Eventos("Microsoft-Windows-Diagnostics-Performance/Operational", "*[System[EventID=100]]", 5);
            if (ev.Count == 0) return;
            var tempos = new List<double>();
            foreach (var e in ev)
            {
                long ms;
                if (long.TryParse(Dado(e, "BootTime"), out ms) && ms > 0) tempos.Add(ms / 1000.0);
            }
            if (tempos.Count == 0) return;
            double ultimo = tempos[0];
            string pos = null;
            long post;
            if (long.TryParse(Dado(ev[0], "BootPostBootTime"), out post)) pos = (post / 1000.0).ToString("0") + " s";
            Nivel n = ultimo >= 90 ? Nivel.Atencao : ultimo >= 45 ? Nivel.Info : Nivel.Ok;
            var a = Novo(n, "Tempo de inicialização", ultimo.ToString("0") + " s no último boot completo");
            a.Detalhe = "Medido pelo próprio Windows, do ligar até a área de trabalho ficar utilizável" + (pos != null ? " (" + pos + " disso foram depois do login, carregando programas da inicialização)" : "") + "." +
                "\nÚltimos boots: " + string.Join(", ", tempos.Select(t => t.ToString("0") + " s")) +
                "\nObs.: o Windows só mede boots completos; com a Inicialização Rápida ligada, a maioria dos \"ligar\" não entra nessa conta.";
            if (n != Nivel.Ok)
            {
                a.Passos.Add("Tire da inicialização o que não precisa (item \"Programas que abrem com o Windows\").");
                a.Passos.Add("Se o Windows está num HD mecânico, migrar para SSD é o que mais reduz esse tempo.");
                a.Passos.Add("Na BIOS, desligue controladoras que não usa e coloque o disco do Windows como primeiro boot.");
            }
        }

        class ErrosDeDisco { public int Graves, Repeticoes, Corrupcao; public List<EventRecord> Eventos = new List<EventRecord>(); public HashSet<char> Letras = new HashSet<char>(); }

        void ErrosDisco()
        {
            string xp = "*[System[(Provider[@Name='disk'] and (EventID=7 or EventID=11 or EventID=51 or EventID=153)) or " +
                        "(Provider[@Name='Ntfs' or @Name='Microsoft-Windows-Ntfs'] and EventID=55)]" +
                        " and System[" + Ultimos30Dias + "]]";
            var ev = Eventos("System", xp, 500);
            if (ev.Count == 0) { Novo(Nivel.Ok, "Erros de disco (30 dias)", "Nenhum"); return; }

            // agrupa por disco: eventos "disk" citam o número; NTFS 55 cita a letra da unidade
            var porDisco = new Dictionary<string, ErrosDeDisco>();
            Func<string, ErrosDeDisco> grupo = k => { ErrosDeDisco g; if (!porDisco.TryGetValue(k, out g)) porDisco[k] = g = new ErrosDeDisco(); return g; };
            foreach (var e in ev)
            {
                string chave;
                char letra = '\0';
                if (e.Id == 55)
                {
                    string vol = "";
                    try { vol = Util.S(e.Properties[0].Value); } catch { }
                    if (vol.Length >= 2 && vol[1] == ':') letra = char.ToUpperInvariant(vol[0]);
                    var d = letra == '\0' ? null : discos.FirstOrDefault(x => x.Letras.Contains(letra));
                    chave = d != null ? d.Id : letra != '\0' ? letra + ":" : "?";
                }
                else
                {
                    var m = System.Text.RegularExpressions.Regex.Match(Descricao(e), @"(?:Harddisk|Disco |Disk )(\d+)");
                    chave = m.Success ? m.Groups[1].Value : "?";
                }
                var g = grupo(chave);
                g.Eventos.Add(e);
                if (letra != '\0') g.Letras.Add(letra);
                if (e.Id == 55) g.Corrupcao++;
                else if (e.Id == 153) g.Repeticoes++;
                else g.Graves++;
            }

            foreach (var kv in porDisco)
            {
                var g = kv.Value;
                var d = discos.FirstOrDefault(x => x.Id == kv.Key);
                bool conectado = d != null;
                string nome = d != null ? "Disco " + d.Id + " — " + d.Nome + (d.Letras.Count > 0 ? " (" + string.Join(", ", d.Letras.Select(c => c + ":")) + ")" : "")
                    : kv.Key.EndsWith(":") ? "Unidade " + kv.Key + " (não conectada agora)"
                    : kv.Key == "?" ? "Disco não identificado" : "Disco " + kv.Key + " (não conectado agora)";
                var partes = new List<string>();
                if (g.Graves > 0) partes.Add(g.Graves + " erro(s) de leitura/gravação");
                if (g.Corrupcao > 0) partes.Add(g.Corrupcao + " corrupção(ões) do sistema de arquivos");
                if (g.Repeticoes > 0) partes.Add(g.Repeticoes + " operação(ões) repetida(s)");
                Nivel n = (g.Graves > 0 || g.Corrupcao > 0) && conectado ? Nivel.Critico : Nivel.Atencao;

                var a = Novo(n, "Erros de disco (30 dias): " + nome, string.Join(", ", partes));
                var sb = new StringBuilder();
                if (!conectado) sb.AppendLine("Este disco não está conectado agora — provavelmente um HD externo ou pendrive. Os erros aconteceram enquanto ele estava ligado.");
                if (g.Graves > 0) sb.AppendLine("Erros de leitura/gravação (disk 7/11/51): o disco não conseguiu ler ou gravar um setor. É o sinal mais sério; costuma ser setor defeituoso, cabo/porta ruim ou disco desconectado durante o uso.");
                if (g.Corrupcao > 0) sb.AppendLine("Corrupção do sistema de arquivos (NTFS 55): a estrutura da partição tem erros. Acontece por remoção sem \"Ejetar\", queda de energia ou disco falhando. Precisa de chkdsk.");
                if (g.Repeticoes > 0) sb.AppendLine("Operações repetidas (disk 153): o disco demorou a responder e o Windows tentou de novo. Em HD mecânico é sinal de setores ficando fracos ou de cabo/energia instável; deixa o PC travando por instantes.");
                sb.AppendLine();
                sb.AppendLine("Mais recentes:");
                foreach (var e in g.Eventos.Take(6)) sb.AppendLine("  " + Data(e) + "  " + e.ProviderName + " " + e.Id + ": " + Descricao(e));
                a.Detalhe = sb.ToString().TrimEnd();

                a.Passos.Add("Faça backup dos arquivos importantes deste disco antes de tudo.");
                if (!conectado)
                {
                    a.Passos.Add("Conecte o disco e rode este app de novo: ele vai mostrar a saúde do disco e oferecer o chkdsk.");
                    a.Passos.Add("Sempre use \"Ejetar\" antes de desconectar HDs externos e pendrives.");
                }
                a.Passos.Add("Confira o S.M.A.R.T. com o CrystalDiskInfo. \"Cuidado\" ou setores realocados/pendentes = disco indo embora; troque.");
                if (g.Graves > 0 || g.Repeticoes > 0) a.Passos.Add("Se o S.M.A.R.T. estiver bom: troque o cabo SATA (ou o cabo USB/case, se for externo) e a porta.");
                char letraAlvo = d != null && d.Letras.Count > 0 ? d.Letras[0] : g.Letras.Count > 0 ? g.Letras.First() : '\0';
                if (letraAlvo != '\0')
                    a.Passos.Add("Verifique o sistema de arquivos: Prompt como administrador > chkdsk " + letraAlvo + ": /scan (com /f ele corrige; na unidade do Windows a correção é feita no próximo boot).");
                if (conectado && letraAlvo != '\0')
                {
                    char l = letraAlvo;
                    a.Acao = new Acao
                    {
                        Nome = "Verificar " + l + ": (chkdsk /scan)",
                        Automatica = false,
                        Descricao = "Abre uma janela rodando chkdsk " + l + ": /scan, que verifica sem desmontar a unidade.",
                        Executar = log => { System.Diagnostics.Process.Start("cmd.exe", "/k chkdsk " + l + ": /scan"); return "Verificação iniciada em outra janela."; }
                    };
                }

                // marca o item do disco em "Armazenamento" também
                Achado item;
                if (d != null && achadoDisco.TryGetValue(d.Id, out item))
                {
                    item.Nivel = Pior(item.Nivel, n);
                    item.Resultado = (item.Resultado.StartsWith("Saudável") || item.Resultado.StartsWith("Sem problemas") ? "" : item.Resultado + "; ") + "erros registrados pelo Windows (veja Saúde do sistema)";
                    if (item.Passos.Count == 0) item.Passos.Add("Veja o item \"Erros de disco\" em Saúde do sistema para o passo a passo.");
                }
            }
        }
        void ErrosWhea()
        {
            var ev = Eventos("System", "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and " + Ultimos30Dias + "]]", 500);
            if (ev.Count == 0) { Novo(Nivel.Ok, "Erros de hardware WHEA (30 dias)", "Nenhum"); return; }
            int fatais = ev.Count(e => e.Level == 1 || e.Level == 2);
            var a = Novo(fatais > 0 || ev.Count >= 20 ? Nivel.Critico : Nivel.Atencao, "Erros de hardware WHEA (30 dias)",
                ev.Count + (ev.Count >= 500 ? "+" : "") + " erros" + (fatais > 0 ? " (" + fatais + " graves)" : " corrigidos"));
            a.Detalhe = "WHEA são erros que o próprio processador, a memória ou o barramento PCIe reportam. Erros \"corrigidos\" não travam o PC, mas indicam instabilidade: overclock/undervolt no limite, memória com timings apertados, ou falha de hardware.\n\nMais recentes:\n" +
                string.Join("\n", ev.Take(8).Select(e => "  " + Data(e) + "  evento " + e.Id + ": " + Descricao(e)));
            a.Passos.Add("Se o PC tem overclock, undervolt ou XMP: volte um passo (menos clock/mais tensão, ou XMP desligado) e veja se os erros param.");
            a.Passos.Add("Veja na descrição o componente: \"Processor Core\"/\"Cache\" = CPU; \"Memory\" = RAM; \"PCI Express\" = placa de vídeo/SSD NVMe/slot.");
            a.Passos.Add("Para erros de PCI Express: reencaixe a placa/SSD e, na BIOS, fixe o slot em Gen3 para testar.");
            a.Passos.Add("Teste a memória com MemTest86 (pendrive de boot) por pelo menos uma passada completa.");
            a.Passos.Add("Atualize a BIOS da placa-mãe e o driver do chipset.");
            a.Acao = new Acao
            {
                Nome = "Abrir Visualizador de Eventos",
                Automatica = false,
                Descricao = "Abre o Visualizador de Eventos para ver os erros completos (Logs do Windows > Sistema, fonte WHEA-Logger).",
                Executar = log => { Util.Abrir("eventvwr.msc"); return "Aberto."; }
            };
        }

        void Travamentos()
        {
            var bsod = Eventos("System", "*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001 and " + Ultimos30Dias + "]]", 50);
            var queda = Eventos("System", "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and " + Ultimos30Dias + "]]", 50);
            if (bsod.Count == 0 && queda.Count == 0) { Novo(Nivel.Ok, "Telas azuis e desligamentos inesperados (30 dias)", "Nenhum"); return; }
            Nivel n = bsod.Count >= 2 || queda.Count >= 3 ? Nivel.Critico : Nivel.Atencao;
            var partes = new List<string>();
            if (bsod.Count > 0) partes.Add(bsod.Count + " tela(s) azul(is)");
            if (queda.Count > 0) partes.Add(queda.Count + " desligamento(s) inesperado(s)");
            var a = Novo(n, "Telas azuis e desligamentos inesperados (30 dias)", string.Join(", ", partes));
            var sb = new StringBuilder();
            sb.AppendLine("\"Desligamento inesperado\" (Kernel-Power 41) é quando o PC reiniciou ou desligou sem passar pelo desligamento normal: travou, faltou energia ou você segurou o botão.");
            foreach (var e in bsod.Take(5))
            {
                string cod = Dado(e, "param1");
                sb.AppendLine("  " + Data(e) + "  tela azul" + (string.IsNullOrEmpty(cod) ? "" : ", código " + cod) + ": " + Descricao(e));
            }
            foreach (var e in queda.Take(5))
            {
                string cod = Dado(e, "BugcheckCode");
                sb.AppendLine("  " + Data(e) + "  desligamento inesperado" + (cod != null && cod != "0" ? " (bugcheck " + cod + ")" : ""));
            }
            a.Detalhe = sb.ToString().TrimEnd();
            a.Passos.Add("Anote o código da tela azul e pesquise junto com o nome do arquivo .sys citado, se houver.");
            a.Passos.Add("Se tem overclock/XMP/undervolt, volte para o padrão e veja se para de acontecer.");
            a.Passos.Add("Atualize o driver da placa de vídeo e o chipset (sites da NVIDIA/AMD/Intel e da placa-mãe).");
            a.Passos.Add("Verifique os arquivos do Windows com \"Corrigir agora\" (DISM + SFC).");
            a.Passos.Add("Desligamentos sem tela azul em jogos costumam ser fonte ou temperatura: confira as temperaturas e a fonte.");
            a.Acao = new Acao
            {
                Nome = "Verificar arquivos do Windows (DISM + SFC)",
                Automatica = false,
                Descricao = "Abre uma janela que roda DISM /RestoreHealth e depois SFC /scannow. Leva de 10 a 30 minutos; não feche a janela.",
                Executar = log =>
                {
                    System.Diagnostics.Process.Start("cmd.exe", "/k DISM /Online /Cleanup-Image /RestoreHealth && sfc /scannow");
                    return "Verificação iniciada em outra janela.";
                }
            };
        }

        void Antivirus()
        {
            var lista = new List<string>();
            foreach (var o in Util.Wmi(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
            {
                long st = Util.L(o["productState"]);
                bool ligado = ((st >> 12) & 0xF) == 1 || ((st >> 12) & 0xF) == 3;
                if (ligado) lista.Add(Util.S(o["displayName"]));
            }
            lista = lista.Distinct().ToList();
            if (lista.Count == 0)
            {
                var b = Novo(Nivel.Atencao, "Antivírus", "Nenhum ativo");
                b.Passos.Add("Abra Segurança do Windows > Proteção contra vírus e ameaças e ligue a proteção em tempo real.");
                b.Acao = new Acao { Nome = "Abrir Segurança do Windows", Automatica = false, Descricao = "Abre a Segurança do Windows.", Executar = log => { Util.Abrir("windowsdefender:"); return "Aberto."; } };
                return;
            }
            if (lista.Count == 1) { Novo(Nivel.Ok, "Antivírus", lista[0]); return; }
            var a = Novo(Nivel.Atencao, "Antivírus", lista.Count + " ativos ao mesmo tempo: " + string.Join(", ", lista));
            a.Detalhe = "Dois antivírus em tempo real verificam cada arquivo duas vezes e brigam entre si, deixando o PC lento.";
            a.Passos.Add("Escolha um só. O Microsoft Defender já protege bem sozinho.");
            a.Passos.Add("Desinstale o outro pelo Desinstalador ou em Configurações > Aplicativos.");
        }

        void DriverVideo()
        {
            foreach (var o in Util.Wmi(@"root\cimv2", "SELECT Name, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController"))
            {
                string nome = Util.S(o["Name"]);
                if (nome == "" || Util.S(o["PNPDeviceID"]).StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase)) continue; // adaptadores virtuais
                if (nome.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0 || nome.IndexOf("Vídeo Básico", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var b = Novo(Nivel.Critico, "Driver de vídeo", nome + " (sem driver)");
                    b.Detalhe = "A placa de vídeo está rodando com o driver genérico da Microsoft: sem aceleração, jogos e vídeos ficam lentos.";
                    b.Passos.Add("Baixe o driver no site do fabricante (NVIDIA, AMD ou Intel) e instale.");
                    continue;
                }
                DateTime data = DateTime.MinValue;
                string bruto = Util.S(o["DriverDate"]);
                try { if (bruto != "") data = ManagementDateTimeConverter.ToDateTime(bruto); } catch { }
                double meses = data == DateTime.MinValue ? 0 : (DateTime.Now - data).TotalDays / 30.4;
                bool dedicada = nome.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 || nome.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0 || nome.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0;
                Nivel n = dedicada && meses >= 12 ? Nivel.Info : Nivel.Ok;
                var a = Novo(n, "Driver de vídeo: " + nome, "versão " + Util.S(o["DriverVersion"]) + (data != DateTime.MinValue ? ", de " + data.ToString("MM/yyyy") : ""));
                if (n != Nivel.Ok)
                {
                    a.Detalhe = "O driver tem mais de " + (int)meses + " meses. Drivers novos trazem otimizações para jogos lançados depois e correções de travamentos.";
                    a.Passos.Add("Baixe o driver mais recente no site do fabricante (NVIDIA App / AMD Adrenalin / Intel).");
                    a.Passos.Add("Se o driver atual está estável e você não joga lançamentos, não é obrigatório atualizar.");
                }
            }
        }

        void ReinicioPendente()
        {
            bool wu = Util.RegExiste(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            bool cbs = Util.RegExiste(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            if (!wu && !cbs) return;
            var a = Novo(Nivel.Info, "Reinício pendente", "Há atualizações esperando o PC reiniciar");
            a.Detalhe = "Enquanto não reinicia, a atualização fica pela metade e o Windows Update pode ficar trabalhando em segundo plano.";
            a.Passos.Add("Salve seus trabalhos e reinicie o PC (Iniciar > Energia > Reiniciar).");
        }
    }
}
