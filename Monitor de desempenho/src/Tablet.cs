using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace MonitorDesempenho
{
    // Manda as leituras para o app Painel PC do tablet (D:\Claude\Galaxy Tab).
    // O tablet escuta e o PC conecta: não precisa abrir o firewall, e com o cabo USB
    // basta "adb forward tcp:47850 tcp:47850" e o endereço 127.0.0.1.
    // O tablet só comanda o que está em Audio.Executar, e só depois de pareado.
    public class EnvioTablet
    {
        const int PORTA = 47850, PORTA_BUSCA = 47851, HIST = 120;
        public const int IntervaloMs = 500;

        readonly Hub hub;
        readonly AutoResetEvent novidade = new AutoResetEvent(false);
        readonly Dictionary<string, string> ids = new Dictionary<string, string>();
        Thread th;
        volatile bool rodando, ligado, conectado;
        volatile string endereco = "", ultimo = "", estado = "desligado", mensagem;
        volatile bool mandarHist, aceitaControle;
        volatile string desafio = "";
        int ultimoCmd;
        readonly ConcurrentQueue<string> fila = new ConcurrentQueue<string>();
        readonly object travaPar = new object();
        Pareamento par;
        public volatile byte[] Chave;            // null = nenhum tablet pareado
        public volatile int AlertaCpu, AlertaGpu;
        public event Action<string> CodigoPar;   // código para a pessoa comparar com o do tablet
        public readonly Clima Clima = new Clima();
        int climaEnviado;
        string discos = ""; DateTime discosEm;
        readonly List<KeyValuePair<string, string>> temps = new List<KeyValuePair<string, string>>(), fans = new List<KeyValuePair<string, string>>();
        int versao = -1;
        DateTime procurarDeNovo;
        string cpuNome;

        public event Action Mudou;   // conectou ou desconectou (chamado fora da thread da tela)

        public EnvioTablet(Hub h) { hub = h; hub.Atualizado += Montar; }

        public bool Conectado { get { return conectado; } }
        public string Estado { get { return estado; } }

        // endereco vazio = procurar na rede
        public void Configurar(bool ligar, string ip)
        {
            ip = (ip ?? "").Trim();
            if (ip != endereco) { endereco = ip; ultimo = ""; }
            ligado = ligar;
            if (ligar && th == null)
            {
                rodando = true;
                th = new Thread(Laco);
                th.IsBackground = true;
                th.Name = "Tablet";
                th.Start();
            }
            novidade.Set();
        }

        public void Parar()
        {
            rodando = false;
            novidade.Set();
            if (th != null) th.Join(1500);
        }

        void Laco()
        {
            while (rodando)
            {
                if (!ligado) { estado = "desligado"; novidade.WaitOne(1000); continue; }
                string alvo = endereco.Length > 0 ? endereco : ultimo;
                try
                {
                    if (alvo.Length == 0) { estado = "procurando na rede…"; alvo = Procurar(); }
                    if (alvo != null) Conversar(alvo);
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is SocketException || e is ObjectDisposedException)) Program.Registrar(e);
                }
                if (conectado) { conectado = false; Avisar(); }
                else ultimo = "";             // não atendeu: o IP pode ter mudado
                if (rodando && ligado)
                {
                    estado = endereco.Length > 0 ? "sem resposta de " + endereco : "procurando na rede…";
                    Thread.Sleep(2000);
                }
            }
        }

        void Avisar() { var m = Mudou; if (m != null) { try { m(); } catch { } } }

        void Conversar(string ip)
        {
            using (var c = new TcpClient(AddressFamily.InterNetwork))
            {
                var r = c.BeginConnect(ip, PORTA, null, null);
                if (!r.AsyncWaitHandle.WaitOne(2500)) return;
                c.EndConnect(r);
                c.NoDelay = true;
                var st = c.GetStream();
                st.ReadTimeout = 4000; st.WriteTimeout = 4000;
                string ola = LerLinha(st);
                if (ola != "PCPAINEL 1" && ola != "PCPAINEL 2") return;
                aceitaControle = ola == "PCPAINEL 2";

                desafio = Pareamento.Hex(Pareamento.Aleatorio(16)); ultimoCmd = 0;
                string x; while (fila.TryDequeue(out x)) { }
                mandarHist = true; mensagem = null; climaEnviado = -1;
                ultimo = ip; estado = "conectado em " + ip; conectado = true;
                Avisar();
                st.ReadTimeout = 6000;   // o tablet responde "ok" a cada leitura
                var leitor = new Thread(() =>
                {
                    try { while (true) Recebeu(LerLinha(st)); }
                    catch (Exception e)
                    {
                        if (!(e is IOException || e is ObjectDisposedException || e is FormatException || e is System.Security.Cryptography.CryptographicException)) Program.Registrar(e);
                    }
                    c.Close();
                    novidade.Set();
                });
                leitor.IsBackground = true; leitor.Name = "Tablet leitura";
                leitor.Start();
                while (rodando && ligado && leitor.IsAlive && (endereco.Length == 0 || endereco == ip))
                {
                    string m;
                    if (!fila.TryDequeue(out m)) { m = mensagem; mensagem = null; }
                    if (m == null) { novidade.WaitOne(1000); continue; }
                    var b = Encoding.UTF8.GetBytes(m + "\n");
                    st.Write(b, 0, b.Length);
                }
            }
        }

        // ------------------------------------------------------------ controles do tablet
        void Manda(string s) { fila.Enqueue(s); novidade.Set(); }

        public bool AceitaControle { get { return conectado && aceitaControle; } }

        // chamado pelo menu: só o PC começa um pareamento
        public void Parear()
        {
            lock (travaPar) { if (par != null) par.Dispose(); par = new Pareamento(); Manda(par.Passo1()); }
        }

        public void ResponderPar(bool sim)
        {
            lock (travaPar)
            {
                if (par == null || par.Chave == null) return;
                if (sim) { Chave = par.Chave; Manda(par.Passo3()); } else Manda("{\"par\":0}");
                par.Dispose(); par = null;
            }
        }

        void Recebeu(string l)
        {
            if (l == "ok") return;
            var p = l.Split(' ');
            if (p[0] == "par1" && p.Length == 3)
            {
                string codigo;
                lock (travaPar)
                {
                    if (par == null || par.Chave != null) return;
                    par.Recebe(Pareamento.DeHex(p[1]), Pareamento.DeHex(p[2]));
                    codigo = par.Codigo;
                    Manda(par.Passo2());
                }
                var f = CodigoPar; if (f != null) f(codigo);
            }
            else if (p[0] == "cmd" && p.Length == 4)
            {
                // assinado com a chave do pareamento; desafio e contador impedem repetir um comando gravado
                var k = Chave; int n;
                if (k == null || !int.TryParse(p[1], out n) || n <= ultimoCmd) return;
                if (!Pareamento.Igual(p[3], Pareamento.Mac(k, desafio + " " + n + " " + p[2]))) return;
                ultimoCmd = n;
                Audio.Executar(p[2]);
            }
        }

        static string LerLinha(Stream s)
        {
            var sb = new StringBuilder();
            int c;
            while ((c = s.ReadByte()) != '\n')
            {
                if (c < 0 || sb.Length > 400) throw new IOException("tablet encerrou");
                sb.Append((char)c);
            }
            return sb.ToString();
        }

        static string Procurar()
        {
            var socks = new List<UdpClient>();
            try
            {
                var pergunta = Encoding.UTF8.GetBytes("PCPAINEL?");
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != AddressFamily.InterNetwork || a.IPv4Mask == null) continue;
                        try
                        {
                            byte[] ip = a.Address.GetAddressBytes(), mk = a.IPv4Mask.GetAddressBytes();
                            for (int i = 0; i < 4; i++) ip[i] |= (byte)~mk[i];
                            var u = new UdpClient(new IPEndPoint(a.Address, 0));
                            socks.Add(u);
                            u.EnableBroadcast = true;
                            u.Send(pergunta, pergunta.Length, new IPEndPoint(new IPAddress(ip), PORTA_BUSCA));
                        }
                        catch (SocketException) { }
                    }
                }
                for (int t = 0; t < 15; t++)
                {
                    Thread.Sleep(100);
                    foreach (var u in socks)
                    {
                        try
                        {
                            if (u.Available == 0) continue;
                            var de = new IPEndPoint(IPAddress.Any, 0);
                            if (Encoding.UTF8.GetString(u.Receive(ref de)).StartsWith("PCPAINEL ")) return de.Address.ToString();
                        }
                        catch (SocketException) { }
                    }
                }
                return null;
            }
            finally { foreach (var u in socks) u.Close(); }
        }

        // ------------------------------------------------------------ mensagem
        // Roda na thread dos sensores, a cada leitura.
        void Montar()
        {
            if (!conectado) return;
            lock (hub.Trava) mensagem = Json();
            novidade.Set();
        }

        Sensor S(string chave)
        {
            string id;
            return ids.TryGetValue(chave, out id) ? hub.Achar(id) : null;
        }

        // Os sensores do HWiNFO aparecem depois e mudam de nome conforme o idioma.
        void Escolher()
        {
            if (versao == hub.Versao && DateTime.Now < procurarDeNovo) return;
            versao = hub.Versao;
            procurarDeNovo = DateTime.Now.AddSeconds(10);
            ids["cpu"] = "win.cpu"; ids["cpuC"] = "win.cpu.clock";
            ids["gpu"] = "nv0.uso"; ids["gpuT"] = "nv0.temp"; ids["gpuC"] = "nv0.clock";
            ids["ram"] = "win.ram.uso"; ids["vram"] = "nv0.vram";
            ids["down"] = "win.rede.down"; ids["up"] = "win.rede.up";
            ids["fps"] = "rtss.fps"; ids["ft"] = "rtss.ft";
            ids["cpuT"] = hub.AcharTempCpu() ?? "";
            ids["cpuW"] = hub.AcharPotCpu() ?? "";
            ids["gpuW"] = hub.AcharPotGpu() ?? "";
            ids["leit"] = "win.disco.leit"; ids["escr"] = "win.disco.escr";
            EscolherExtras();
        }

        static string Num(double v) { return Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture); }

        static string Txt(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ' || char.IsSurrogate(c)) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        static bool Bom(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        string Json()
        {
            Escolher();
            var sb = new StringBuilder("{\"v\":1,\"dt\":" + hub.Intervalo);
            foreach (var k in new[] { "cpu", "cpuT", "cpuC", "cpuW", "gpu", "gpuT", "gpuC", "gpuW", "ram", "vram", "down", "up", "fps", "ft", "leit", "escr" })
            {
                var s = S(k);
                if (s == null || !s.Valido || !Bom(s.Valor)) continue;
                sb.Append(",\"" + k + "\":" + Num(s.Valor));
                if ((k == "ram" || k == "vram") && s.MaxPadrao > 0) sb.Append(",\"" + k + "Max\":" + Num(s.MaxPadrao));
            }
            var app = hub.Achar("rtss.app");
            if (app != null && app.Valido) sb.Append(",\"app\":" + Txt(app.Texto));
            var g = hub.Achar("nv0.uso");
            if (g != null) sb.Append(",\"gpuNome\":" + Txt(g.Grupo));
            sb.Append(",\"cpuNome\":" + Txt(NomeCpu()));
            var agora = DateTime.Now;
            sb.Append(",\"hora\":" + Txt(agora.ToString("HH:mm")));
            sb.Append(",\"data\":" + Txt(agora.ToString("dddd, d 'de' MMMM", CultureInfo.GetCultureInfo("pt-BR"))));

            sb.Append(",\"cpuA\":" + AlertaCpu + ",\"gpuA\":" + AlertaGpu);
            Lista(sb, "temps", temps); Lista(sb, "fans", fans);
            sb.Append(",\"discos\":[" + Discos() + "]");
            int vol, mic; bool mudo;
            Audio.Estado(out vol, out mudo, out mic);
            sb.Append(",\"vol\":" + vol + ",\"mudo\":" + (mudo ? 1 : 0) + ",\"mic\":" + mic);
            var ch = Chave;
            if (ch != null) sb.Append(",\"kid\":\"" + Pareamento.Id(ch) + "\",\"desafio\":\"" + desafio + "\"");

            int cv = Clima.Versao; string cj = Clima.Json;   // só vai quando muda ou quando o tablet conecta
            if (cv != climaEnviado && cj != null) { climaEnviado = cv; sb.Append(",\"clima\":" + cj); }

            sb.Append(",\"th\":[");
            Sensor t;
            for (int i = 0; (t = hub.Achar("win.cpu.t" + i)) != null; i++)
                sb.Append(i > 0 ? "," : "").Append(t.Valido ? Num(t.Valor) : "0");
            sb.Append("]");

            if (mandarHist)   // o gráfico já nasce cheio
            {
                mandarHist = false;
                sb.Append(",\"hist\":{");
                bool primeiro = true;
                foreach (var k in new[] { "cpu", "gpu", "cpuT", "gpuT", "down", "up", "fps" })
                {
                    sb.Append(primeiro ? "" : ",").Append("\"" + k + "\":[");
                    primeiro = false;
                    var s = S(k);
                    // a amostra 0 é a atual, que já vai no corpo da mensagem
                    if (s != null)
                        for (int i = Math.Min(HIST, s.Qtd - 1); i >= 1; i--)
                            sb.Append(Bom(s.Amostra(i)) ? Num(s.Amostra(i)) : "null").Append(i > 1 ? "," : "");
                    sb.Append("]");
                }
                sb.Append("}");
            }
            return sb.Append("}").ToString();
        }

        // Discos, memória e ponto quente da GPU; nomes curtos para caber no tablet.
        void EscolherExtras()
        {
            temps.Clear(); fans.Clear();
            var gruposVistos = new HashSet<string>();
            foreach (var f in hub.Fontes)
            {
                if (!(f is FonteHwinfo)) continue;
                foreach (var s in f.Sensores)
                {
                    if (!s.Valido) continue;
                    string g = s.Grupo, n = s.Nome.ToLowerInvariant();
                    if (s.Tipo == 1 && temps.Count < 9)
                    {
                        int a = g.LastIndexOf('['), b = g.LastIndexOf(']');
                        if (g.StartsWith("S.M.A.R.T") && gruposVistos.Add(g))
                            temps.Add(Par("Disco " + (a >= 0 && b > a ? g.Substring(a + 1, b - a - 1) : ""), s.Id));
                        else if (s.Nome.StartsWith("DIMM["))
                        {
                            int d = s.Nome.LastIndexOf("DIMM_");
                            temps.Add(Par("Memória " + (d > 0 ? s.Nome.Substring(d + 5).TrimEnd(')') : ""), s.Id));
                        }
                        else if (n.Contains("ponto quente") || n.Contains("hot spot")) temps.Add(Par("GPU ponto quente", s.Id));
                    }
                    else if (s.Tipo == 3 && fans.Count < 9)
                    {
                        bool gpu = n.StartsWith("gpu");
                        if (!gpu && s.Valor <= 0) continue;   // conector vazio; a da GPU para de propósito
                        string nome = gpu ? "GPU " + n.Substring(n.Length - 1) : n.StartsWith("cpufan") ? "CPU" : n.StartsWith("sysfan") ? "Gabinete" : s.Nome;
                        fans.Add(Par(nome, s.Id));
                    }
                }
            }
        }

        static KeyValuePair<string, string> Par(string nome, string id) { return new KeyValuePair<string, string>(nome.Trim(), id); }

        void Lista(StringBuilder sb, string chave, List<KeyValuePair<string, string>> l)
        {
            sb.Append(",\"" + chave + "\":[");
            bool primeiro = true;
            foreach (var p in l)
            {
                var s = hub.Achar(p.Value);
                if (s == null || !s.Valido || !Bom(s.Valor)) continue;
                sb.Append(primeiro ? "" : ",").Append("[" + Txt(p.Key) + "," + Num(s.Valor) + "]");
                primeiro = false;
            }
            sb.Append("]");
        }

        // espaço de cada disco fixo, em GB; muda devagar
        string Discos()
        {
            if (DateTime.Now < discosEm) return discos;
            discosEm = DateTime.Now.AddSeconds(20);
            var sb = new StringBuilder();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    const double GB = 1024.0 * 1024 * 1024;
                    sb.Append(sb.Length > 0 ? "," : "").Append("[" + Txt(d.Name.TrimEnd('\\')) + "," + Num((d.TotalSize - d.TotalFreeSpace) / GB) + "," + Num(d.TotalSize / GB) + "]");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return discos = sb.ToString();
        }

        string NomeCpu()
        {
            if (cpuNome != null) return cpuNome;
            string n = null;
            try { n = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string; } catch { }
            n = (n ?? "CPU").Replace("(R)", "").Replace("(TM)", "").Replace("CPU ", "");
            int arroba = n.IndexOf('@');
            if (arroba > 0) n = n.Substring(0, arroba);
            while (n.Contains("  ")) n = n.Replace("  ", " ");
            return cpuNome = n.Trim();
        }
    }
}
