using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Otimizador
{
    partial class Analisador
    {
        const string EnergiaEconomia = "a1841308-3541-4fab-bc81-f71556f20b4a";
        const string EnergiaEquilibrado = "381b4222-f694-41f0-9685-ff5bb260df2e";
        const string EnergiaAlto = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        const string EnergiaMaximo = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        static readonly Guid SubProcessador = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        static readonly Guid ProcMax = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec");
        static readonly Guid ProcMin = new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c");

        string nomeCpu = "";
        static bool Notebook
        {
            get { return SystemInformation.PowerStatus.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery; }
        }

        void Processador()
        {
            var cpus = Util.Wmi(@"root\cimv2", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
            int nucleos = 0, threads = 0;
            foreach (var c in cpus)
            {
                nomeCpu = Regex.Replace(Util.S(c["Name"]), @"\s+", " ");
                nucleos += (int)Util.L(c["NumberOfCores"]);
                threads += (int)Util.L(c["NumberOfLogicalProcessors"]);
            }
            var a = Novo(Nivel.Ok, "Processador", nomeCpu);
            a.Detalhe = (cpus.Count > 1 ? cpus.Count + " processadores, " : "") + nucleos + " núcleos / " + threads + " threads, até " +
                (Util.L(cpus[0]["MaxClockSpeed"]) / 1000.0).ToString("0.00") + " GHz (valor informado pelo Windows).";
        }

        static string AtivarEsquema(string guid, Action<string> log)
        {
            int c;
            Util.Rodar("powercfg.exe", "/setactive " + guid, 30000, out c);
            if (c == 0) return guid;
            // esquema escondido/inexistente: cria uma cópia dele e ativa
            string s = Util.Rodar("powercfg.exe", "/duplicatescheme " + guid, 30000, out c);
            var m = Regex.Match(s, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            if (c != 0 || !m.Success) { log(s.Trim()); return null; }
            Util.Rodar("powercfg.exe", "/setactive " + m.Value, 30000, out c);
            return c == 0 ? m.Value : null;
        }

        void PlanoEnergia()
        {
            string s = Util.Rodar("powercfg.exe", "/getactivescheme");
            var m = Regex.Match(s, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\((.*)\)");
            if (!m.Success) throw new Exception("powercfg não informou o plano ativo.");
            string guid = m.Groups[1].Value.ToLowerInvariant(), nome = m.Groups[2].Value.Trim();
            bool note = Notebook;

            Nivel n = Nivel.Ok;
            if (guid == EnergiaEconomia) n = Nivel.Atencao;
            else if (guid == EnergiaEquilibrado && !note) n = Nivel.Info;
            var a = Novo(n, "Plano de energia", nome);
            if (guid == EnergiaEconomia)
                a.Detalhe = "O plano Economia de energia segura o clock do processador e deixa o PC visivelmente mais lento.";
            else if (guid == EnergiaEquilibrado && !note)
                a.Detalhe = "O Equilibrado baixa o clock quando o PC está ocioso e demora um pouco para subir. Num desktop, o Alto desempenho deixa a resposta mais rápida, com gasto de energia um pouco maior em repouso.";
            else if (guid == EnergiaEquilibrado)
                a.Detalhe = "Em notebook o Equilibrado é o recomendado. Quando estiver na tomada e precisar de desempenho, use o modo de energia \"Melhor desempenho\" em Configurações > Sistema > Energia.";
            else
                a.Detalhe = "Plano de alto desempenho ativo.";
            if (n != Nivel.Ok)
            {
                a.Passos.Add("Use \"Corrigir agora\" para ativar o plano Alto desempenho.");
                a.Passos.Add("Ou manualmente: Painel de Controle > Opções de Energia > Alto desempenho (em \"Mostrar planos adicionais\").");
                a.Passos.Add("Para voltar: o mesmo caminho, escolhendo \"" + nome + "\".");
                a.Acao = new Acao
                {
                    Nome = "Ativar plano Alto desempenho",
                    Descricao = "Troca o plano de energia de \"" + nome + "\" para Alto desempenho.",
                    Padrao = !note,
                    MudaConfig = true,
                    Executar = log => AtivarEsquema(EnergiaAlto, log) != null ? "Plano Alto desempenho ativado." : "Não foi possível ativar o plano."
                };
            }

            // limite de clock escondido dentro do plano
            Guid esquema = new Guid(guid), sub = SubProcessador, max = ProcMax, min = ProcMin;
            uint vmax, vmin;
            if (Util.PowerReadACValueIndex(IntPtr.Zero, ref esquema, ref sub, ref max, out vmax) == 0 && vmax < 100)
            {
                var b = Novo(Nivel.Atencao, "Limite do processador", "Estado máximo do processador em " + vmax + "% (na tomada)");
                b.Detalhe = "O plano de energia \"" + nome + "\" limita o processador a " + vmax + "% — isso costuma desligar o turbo e derruba bastante o desempenho. Às vezes é feito de propósito para baixar temperatura.";
                b.Passos.Add("Se não foi você que limitou, use \"Corrigir agora\" para voltar a 100%.");
                b.Passos.Add("Manualmente: Opções de Energia > Alterar configurações do plano > Alterar configurações de energia avançadas > Gerenciamento de energia do processador > Estado máximo do processador = 100%.");
                b.Acao = new Acao
                {
                    Nome = "Estado máximo do processador = 100%",
                    Descricao = "Volta o estado máximo do processador para 100% no plano \"" + nome + "\".",
                    Padrao = true,
                    MudaConfig = true,
                    Executar = log =>
                    {
                        int c;
                        Util.Rodar("powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX 100", 30000, out c);
                        Util.Rodar("powercfg.exe", "/setactive SCHEME_CURRENT", 30000, out c);
                        return c == 0 ? "Estado máximo em 100%." : "Falhou (código " + c + ").";
                    }
                };
            }
            if (Util.PowerReadACValueIndex(IntPtr.Zero, ref esquema, ref sub, ref min, out vmin) == 0 && vmin == 100 && note)
            {
                var b = Novo(Nivel.Info, "Mínimo do processador", "Estado mínimo do processador em 100%");
                b.Detalhe = "O processador nunca baixa o clock em repouso: esquenta e gasta mais sem ganho real no dia a dia.";
                b.Passos.Add("Opções de Energia > configurações avançadas > Estado mínimo do processador = 5%.");
            }
        }

        void UsoCpu()
        {
            // amostra de 2 s do uso total e por processo
            var antes = new Dictionary<int, TimeSpan>();
            var nomes = new Dictionary<int, string>();
            foreach (var p in Process.GetProcesses())
            {
                try { antes[p.Id] = p.TotalProcessorTime; nomes[p.Id] = p.ProcessName; } catch { }
                p.Dispose();
            }
            long i1, k1, u1, i2, k2, u2;
            Util.GetSystemTimes(out i1, out k1, out u1);
            var rel = Stopwatch.StartNew();
            Thread.Sleep(2000);
            Util.GetSystemTimes(out i2, out k2, out u2);
            double decorrido = rel.Elapsed.TotalMilliseconds;
            long total = (k2 - k1) + (u2 - u1);
            double uso = total <= 0 ? 0 : 1.0 - (double)(i2 - i1) / total;

            var porNome = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    TimeSpan t0;
                    if (antes.TryGetValue(p.Id, out t0) && nomes[p.Id] == p.ProcessName)
                    {
                        double pct = (p.TotalProcessorTime - t0).TotalMilliseconds / decorrido / Environment.ProcessorCount;
                        if (pct > 0) { double v; porNome.TryGetValue(p.ProcessName, out v); porNome[p.ProcessName] = v + pct; }
                    }
                }
                catch { }
                p.Dispose();
            }
            porNome.Remove("Idle");
            var top = porNome.OrderByDescending(x => x.Value).Take(6).Where(x => x.Value >= 0.01).ToList();

            Nivel n = uso >= 0.80 ? Nivel.Critico : uso >= 0.50 ? Nivel.Atencao : Nivel.Ok;
            var a = Novo(n, "Uso da CPU agora", Util.Pct(uso) + (top.Count > 0 ? " — mais pesado: " + top[0].Key + " (" + Util.Pct(top[0].Value) + ")" : ""));
            a.Detalhe = "Medido durante 2 segundos da análise. Se você estava jogando ou rodando algo pesado, isso é normal." +
                (top.Count > 0 ? "\n\nProcessos que mais usaram CPU:\n" + string.Join("\n", top.Select(x => "  " + x.Key + ": " + Util.Pct(x.Value))) : "");
            if (n != Nivel.Ok)
            {
                a.Passos.Add("Abra o Gerenciador de Tarefas (Ctrl+Shift+Esc), aba Processos, e ordene por CPU.");
                a.Passos.Add("Se o processo pesado for algo que você não abriu, pesquise o nome dele; pode ser atualização, indexação ou malware.");
                a.Passos.Add("\"Antimalware Service Executable\" alto por muito tempo: verificação do Defender; deixe terminar ou agende em outro horário.");
                a.Passos.Add("Feche ou desinstale programas que ficam pesados em segundo plano.");
                a.Acao = new Acao { Nome = "Abrir Gerenciador de Tarefas", Automatica = false, Descricao = "Abre o Gerenciador de Tarefas.", Executar = log => { Util.Abrir("taskmgr.exe"); return "Aberto."; } };
            }
        }

        void TempoLigado()
        {
            var t = TimeSpan.FromMilliseconds(Util.GetTickCount64());
            string txt = t.Days > 0 ? t.Days + " dias e " + t.Hours + " h" : t.Hours + " h " + t.Minutes + " min";
            bool rapida = Util.L(Util.Reg(Microsoft.Win32.RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled")) == 1;
            Nivel n = t.TotalDays >= 14 ? Nivel.Atencao : t.TotalDays >= 5 ? Nivel.Info : Nivel.Ok;
            var a = Novo(n, "Tempo desde o último reinício", txt);
            a.Detalhe = "Ficar muitos dias sem reiniciar acumula vazamentos de memória de drivers e programas e deixa atualizações pendentes." +
                (rapida ? "\nA Inicialização Rápida está ligada: \"Desligar\" não zera esse contador, só \"Reiniciar\"." : "");
            if (n != Nivel.Ok)
            {
                a.Passos.Add("Salve seus trabalhos e use Iniciar > Energia > Reiniciar (não \"Desligar\").");
                a.Passos.Add("Crie o hábito de reiniciar pelo menos uma vez por semana.");
            }
        }

        // ---------- memória ----------

        void UsoMemoria()
        {
            var m = new Util.MEMORYSTATUSEX();
            if (!Util.GlobalMemoryStatusEx(m)) throw new Exception("GlobalMemoryStatusEx falhou.");
            double uso = m.dwMemoryLoad / 100.0;
            long total = (long)m.ullTotalPhys, usado = (long)(m.ullTotalPhys - m.ullAvailPhys);
            double commit = 1.0 - (double)m.ullAvailPageFile / m.ullTotalPageFile;

            var porNome = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try { long v; porNome.TryGetValue(p.ProcessName, out v); porNome[p.ProcessName] = v + p.WorkingSet64; } catch { }
                p.Dispose();
            }
            var top = porNome.OrderByDescending(x => x.Value).Take(8).ToList();

            Nivel n = uso >= 0.90 ? Nivel.Critico : uso >= 0.80 ? Nivel.Atencao : Nivel.Ok;
            if (commit >= 0.90) n = Pior(n, Nivel.Atencao);
            var a = Novo(n, "Uso da memória (RAM)", Util.Bytes(usado) + " de " + Util.Bytes(total) + " em uso (" + Util.Pct(uso) + ")");
            a.Detalhe = "Memória comprometida (RAM + paginação): " + Util.Pct(commit) + " do limite de " + Util.Bytes((long)m.ullTotalPageFile) + "." +
                "\n\nProgramas que mais usam RAM agora (somando todos os processos de cada um):\n" + string.Join("\n", top.Select(x => "  " + x.Key + ": " + Util.Bytes(x.Value)));
            if (n != Nivel.Ok)
            {
                a.Passos.Add("Feche programas e abas do navegador que não está usando (veja a lista acima).");
                a.Passos.Add("Tire da inicialização programas que ficam abertos sem necessidade (veja Inicialização).");
                if (commit >= 0.90) a.Passos.Add("A memória comprometida está perto do limite: deixe o arquivo de paginação no automático para evitar travamentos por falta de memória.");
                if (total < 16 * GB) a.Passos.Add("Se isso acontece sempre no seu uso normal, vale aumentar a RAM.");
            }
            if (total < 8 * GB - 512 * MB)
            {
                var b = Novo(Nivel.Atencao, "Quantidade de RAM", Util.Bytes(total));
                b.Detalhe = "Com menos de 8 GB o Windows 11 passa a usar muito o arquivo de paginação, e tudo fica lento ao abrir várias coisas.";
                b.Passos.Add("Veja quantos slots livres a placa tem (veja \"Módulos de memória\") e o tipo da memória.");
                b.Passos.Add("Instale mais memória, de preferência em pares iguais para usar dual channel.");
            }
        }

        void ModulosMemoria()
        {
            var mods = Util.Wmi(@"root\cimv2", "SELECT Capacity, Speed, ConfiguredClockSpeed, DeviceLocator, Manufacturer, PartNumber FROM Win32_PhysicalMemory");
            if (mods.Count == 0) return;
            long slots = Util.Wmi(@"root\cimv2", "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray").Sum(o => Util.L(o["MemoryDevices"]));
            var sb = new StringBuilder();
            int lenta = 0, nominal = 0, real = 0;
            foreach (var o in mods)
            {
                long cap = Util.L(o["Capacity"]);
                int sp = (int)Util.L(o["Speed"]), cfg = (int)Util.L(o["ConfiguredClockSpeed"]);
                sb.AppendLine("  " + Util.S(o["DeviceLocator"]) + ": " + Util.Bytes(cap) + ", " + (cfg > 0 ? cfg : sp) + " MT/s" + (sp > 0 && cfg > 0 && cfg != sp ? " (módulo suporta " + sp + ")" : "") +
                    " — " + Util.S(o["Manufacturer"]) + " " + Util.S(o["PartNumber"]));
                if (sp > 0 && cfg > 0 && cfg < sp - 50) lenta++;
                nominal = Math.Max(nominal, sp); if (cfg > 0) real = real == 0 ? cfg : Math.Min(real, cfg);
            }
            bool mesmoTamanho = mods.Select(o => Util.L(o["Capacity"])).Distinct().Count() == 1;
            bool quad = Regex.IsMatch(nomeCpu, @"Xeon.*E5-|Core.*i7-(58|59|68|69|78|79)\d\d|Core.*i9-(79|99|109)\d\d|Threadripper", RegexOptions.IgnoreCase);
            int canais = quad ? 4 : 2;

            Nivel n = Nivel.Ok;
            var problemas = new List<string>();
            var passos = new List<string>();
            if (mods.Count == 1)
            {
                n = Nivel.Atencao;
                problemas.Add("só 1 pente: memória em single channel");
                passos.Add("Com um pente só a memória roda em single channel, com metade da banda. Coloque um segundo pente igual (mesma capacidade e velocidade).");
                passos.Add("Encaixe nos slots indicados no manual da placa para dual channel (geralmente A2 e B2).");
            }
            else if (mods.Count < canais)
            {
                n = Nivel.Info;
                problemas.Add(mods.Count + " pentes em plataforma de " + canais + " canais");
                passos.Add("Seu processador (" + nomeCpu + ") tem " + canais + " canais de memória. Com " + mods.Count + " pentes você usa só " + mods.Count + ". Para banda máxima, use " + canais + " pentes iguais (ou múltiplos de " + canais + ").");
                passos.Add("Confira no manual da placa a ordem dos slots para preencher um pente por canal.");
            }
            else if (mods.Count % 2 == 1 || !mesmoTamanho)
            {
                n = Nivel.Info;
                problemas.Add(!mesmoTamanho ? "pentes de tamanhos diferentes" : "número ímpar de pentes");
                passos.Add("Pentes diferentes ou em número ímpar fazem parte da memória rodar sem multi-canal. Prefira pares/conjuntos iguais.");
            }
            int maisLento = mods.Select(o => (int)Util.L(o["Speed"])).Where(v => v > 0).DefaultIfEmpty(0).Min();
            int limiteCpu = Regex.IsMatch(nomeCpu, @"E5-\d{4}\w* v4", RegexOptions.IgnoreCase) ? 2400 : Regex.IsMatch(nomeCpu, @"E5-\d{4}\w* v3", RegexOptions.IgnoreCase) ? 2133 : 0;
            if (lenta > 0 && real > 0)
            {
                n = Pior(n, Nivel.Info);
                if (maisLento > 0 && real >= maisLento - 50)
                {
                    problemas.Add("todos a " + real + " MT/s por causa do pente mais lento");
                    passos.Add("Os pentes têm velocidades diferentes e todos rodam na velocidade do mais lento (" + maisLento + " MT/s). XMP não resolve isso.");
                    passos.Add("Para ganhar velocidade, use pentes iguais (mesmo modelo e velocidade), de preferência num kit.");
                }
                else if (limiteCpu > 0 && real >= limiteCpu - 50)
                {
                    problemas.Add("no limite do processador (" + limiteCpu + " MT/s)");
                    passos.Add("Seu processador suporta memória até " + limiteCpu + " MT/s; os pentes mais rápidos são reduzidos para isso. Não há o que ganhar aqui.");
                }
                else
                {
                    problemas.Add("rodando a " + real + " MT/s, pentes suportam " + maisLento);
                    passos.Add("A memória está abaixo da velocidade dos pentes. Na BIOS, ative o perfil XMP/DOCP/EXPO e salve.");
                    if (limiteCpu > 0) passos.Add("Seu processador suporta até " + limiteCpu + " MT/s; acima disso não adianta.");
                    else passos.Add("O processador e a placa podem limitar a velocidade; confira o máximo suportado pelo seu processador no site do fabricante.");
                    passos.Add("Depois de mudar, teste a estabilidade (ex.: MemTest86 ou TestMem5) antes de usar no dia a dia.");
                }
            }
            var a = Novo(n, "Módulos de memória", problemas.Count > 0 ? string.Join("; ", problemas) : mods.Count + " pentes, " + (real > 0 ? real : nominal) + " MT/s");
            a.Detalhe = mods.Count + " pente(s) instalados" + (slots > 0 ? " em " + slots + " slots" : "") + ":\n" + sb.ToString().TrimEnd();
            a.Passos.AddRange(passos);
        }

        void Paginacao()
        {
            bool auto = false;
            foreach (var o in Util.Wmi(@"root\cimv2", "SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem"))
                auto = o["AutomaticManagedPagefile"] is bool && (bool)o["AutomaticManagedPagefile"];
            var usos = Util.Wmi(@"root\cimv2", "SELECT Name, AllocatedBaseSize, CurrentUsage, PeakUsage FROM Win32_PageFileUsage");
            if (usos.Count == 0)
            {
                var a = Novo(Nivel.Atencao, "Arquivo de paginação", "Desativado");
                a.Detalhe = "Sem arquivo de paginação, quando a RAM enche os programas fecham sozinhos ou o Windows trava, e alguns jogos nem abrem. Mesmo com muita RAM é recomendado deixar ligado.";
                a.Passos.Add("Use \"Corrigir agora\" para deixar o Windows gerenciar o tamanho automaticamente (precisa reiniciar).");
                a.Passos.Add("Manualmente: Win+R > sysdm.cpl > Avançado > Desempenho > Configurações > Avançado > Memória virtual > Alterar > marcar \"Gerenciar automaticamente\".");
                a.Acao = new Acao
                {
                    Nome = "Paginação automática",
                    Descricao = "Liga o arquivo de paginação gerenciado pelo Windows. Vale depois de reiniciar.",
                    Padrao = true,
                    MudaConfig = true,
                    Executar = log => PaginacaoAutomatica()
                };
                return;
            }
            var sb = new StringBuilder();
            long pico = 0, alocado = 0;
            foreach (var o in usos)
            {
                long al = Util.L(o["AllocatedBaseSize"]), pk = Util.L(o["PeakUsage"]);
                sb.AppendLine("  " + Util.S(o["Name"]) + ": " + al + " MB alocados, uso agora " + Util.L(o["CurrentUsage"]) + " MB, pico " + pk + " MB");
                pico += pk; alocado += al;
            }
            Nivel n = alocado > 0 && pico > alocado * 0.85 && !auto ? Nivel.Atencao : Nivel.Ok;
            var b = Novo(n, "Arquivo de paginação", (auto ? "Automático" : "Tamanho manual") + ", " + Util.Bytes(alocado * MB));
            b.Detalhe = sb.ToString().TrimEnd();
            if (n != Nivel.Ok)
            {
                b.Detalhe += "\nO pico de uso chegou perto do tamanho fixo definido manualmente.";
                b.Passos.Add("Deixe o Windows gerenciar o tamanho (\"Corrigir agora\") ou aumente o tamanho máximo.");
                b.Acao = new Acao { Nome = "Paginação automática", Descricao = "Deixa o Windows gerenciar o tamanho do arquivo de paginação. Vale depois de reiniciar.", Padrao = true, MudaConfig = true, Executar = log => PaginacaoAutomatica() };
            }
        }

        static string PaginacaoAutomatica()
        {
            using (var s = new ManagementObjectSearcher(@"root\cimv2", "SELECT * FROM Win32_ComputerSystem"))
            using (var col = s.Get())
                foreach (ManagementObject o in col)
                {
                    o["AutomaticManagedPagefile"] = true;
                    o.Put(new PutOptions { Type = PutType.UpdateOnly });
                }
            return "Paginação automática ligada. Reinicie o PC para valer.";
        }
    }
}
