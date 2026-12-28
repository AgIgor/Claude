using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace MonitorDesempenho
{
    // Uma leitura qualquer (uso da CPU, temperatura da GPU, FPS...) com o histórico para os gráficos.
    public class Sensor
    {
        public const int TamHist = 600;
        public string Id, Nome, Grupo, Unidade, Fonte;
        public double Valor;
        public string Texto;      // quando não é nulo, é mostrado no lugar do número (ex.: hora)
        public bool Valido;
        public int Casas;
        public double MaxPadrao;  // 0 = escala automática no gráfico
        public int Tipo;          // tipo de leitura do HWiNFO (1 temperatura, 2 tensão...)

        readonly double[] hist = new double[TamHist];
        int pos, qtd;

        public int Qtd { get { return qtd; } }

        public void Empurrar()
        {
            hist[pos] = Valido ? Valor : double.NaN;
            pos = (pos + 1) % TamHist;
            if (qtd < TamHist) qtd++;
        }

        // k = 0 é a amostra mais recente
        public double Amostra(int k)
        {
            if (k >= qtd) return double.NaN;
            int i = pos - 1 - k;
            while (i < 0) i += TamHist;
            return hist[i];
        }

        public string Formatar(int casas)
        {
            if (Texto != null) return Texto;
            if (!Valido || double.IsNaN(Valor) || double.IsInfinity(Valor)) return "—";
            if (casas < 0) casas = Casas;
            return Valor.ToString("N" + casas, CultureInfo.CurrentCulture);
        }
    }

    public abstract class Fonte
    {
        public string Nome;
        public string Dica = "";  // o que fazer quando a fonte não está disponível
        public bool Ativa;
        public bool Mudou;        // a lista de sensores mudou
        public readonly List<Sensor> Sensores = new List<Sensor>();

        protected Sensor Novo(string id, string nome, string grupo, string unidade, int casas, double max)
        {
            var s = new Sensor();
            s.Id = id; s.Nome = nome; s.Grupo = grupo; s.Unidade = unidade; s.Casas = casas; s.MaxPadrao = max; s.Fonte = Nome;
            Sensores.Add(s);
            Mudou = true;
            return s;
        }

        protected void Invalidar()
        {
            foreach (var s in Sensores) s.Valido = false;
        }

        public abstract void Iniciar();
        public abstract void Atualizar();
        public virtual void Fechar() { }
    }

    static class Nativo
    {
        public const uint FILE_MAP_READ = 0x4, FILE_MAP_ALL_ACCESS = 0xF001F;
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr OpenFileMapping(uint acesso, bool herdar, string nome);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr MapViewOfFile(IntPtr h, uint acesso, uint hi, uint lo, UIntPtr bytes);
        [DllImport("kernel32.dll")]
        public static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        public static IntPtr Mais(IntPtr p, long off) { return new IntPtr(p.ToInt64() + off); }

        public static string Ansi(IntPtr p, int max)
        {
            return Bytes(p, max, Encoding.Default);
        }

        public static string Utf8(IntPtr p, int max)
        {
            return Bytes(p, max, Encoding.UTF8);
        }

        static string Bytes(IntPtr p, int max, Encoding enc)
        {
            var b = new byte[max];
            Marshal.Copy(p, b, 0, max);
            int n = Array.IndexOf(b, (byte)0);
            if (n < 0) n = max;
            return enc.GetString(b, 0, n).Trim();
        }
    }

    // ---------------------------------------------------------------- Windows (contadores do sistema)
    public class FonteWindows : Fonte
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MEMSTATUS { public uint dwLength, dwMemoryLoad; public ulong total, avail, totalPage, availPage, totalVirt, availVirt, availExt; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTATUS m);

        PerformanceCounter cpu, clk, dLeit, dEscr, dOcioso;
        PerformanceCounter[] threads;
        Sensor sCpu, sClk, sRamUso, sRamPct, sRamLivre, sDLeit, sDEscr, sDAtiv, sNetDown, sNetUp, sHora, sData;
        Sensor[] sThreads;
        double mhzBase;
        long rx0 = -1, tx0 = -1;
        readonly Stopwatch relNet = new Stopwatch();

        public FonteWindows() { Nome = "Windows"; }

        static PerformanceCounter Contador(string cat, string cont, string inst)
        {
            try { var p = new PerformanceCounter(cat, cont, inst, true); p.NextValue(); return p; }
            catch { return null; }
        }

        static double Ler(PerformanceCounter p, out bool ok)
        {
            ok = false;
            if (p == null) return 0;
            try { double v = p.NextValue(); ok = true; return v; } catch { return 0; }
        }

        public override void Iniciar()
        {
            sCpu = Novo("win.cpu", "CPU uso total", "Processador", "%", 0, 100);
            sClk = Novo("win.cpu.clock", "CPU clock efetivo", "Processador", "MHz", 0, 0);
            sRamUso = Novo("win.ram.uso", "RAM em uso", "Memória", "GB", 1, 0);
            sRamLivre = Novo("win.ram.livre", "RAM livre", "Memória", "GB", 1, 0);
            sRamPct = Novo("win.ram.pct", "RAM uso", "Memória", "%", 0, 100);
            sDLeit = Novo("win.disco.leit", "Disco leitura", "Disco (todos)", "MB/s", 1, 0);
            sDEscr = Novo("win.disco.escr", "Disco escrita", "Disco (todos)", "MB/s", 1, 0);
            sDAtiv = Novo("win.disco.ativ", "Disco atividade", "Disco (todos)", "%", 0, 100);
            sNetDown = Novo("win.rede.down", "Rede download", "Rede", "MB/s", 2, 0);
            sNetUp = Novo("win.rede.up", "Rede upload", "Rede", "MB/s", 2, 0);
            sHora = Novo("win.hora", "Hora", "Relógio", "", 0, 0);
            sData = Novo("win.data", "Data", "Relógio", "", 0, 0);

            cpu = Contador("Processor Information", "% Processor Utility", "_Total")
                  ?? Contador("Processor", "% Processor Time", "_Total");
            clk = Contador("Processor Information", "% Processor Performance", "_Total");
            try
            {
                mhzBase = Convert.ToDouble(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 0));
            }
            catch { mhzBase = 0; }
            dLeit = Contador("PhysicalDisk", "Disk Read Bytes/sec", "_Total");
            dEscr = Contador("PhysicalDisk", "Disk Write Bytes/sec", "_Total");
            dOcioso = Contador("PhysicalDisk", "% Idle Time", "_Total");

            int n = Environment.ProcessorCount;
            threads = new PerformanceCounter[n];
            sThreads = new Sensor[n];
            for (int i = 0; i < n; i++)
            {
                threads[i] = Contador("Processor", "% Processor Time", i.ToString());
                sThreads[i] = Novo("win.cpu.t" + i, "CPU thread " + i, "Processador (por thread)", "%", 0, 100);
            }
            Ativa = true;
        }

        public override void Atualizar()
        {
            bool ok;
            double v = Ler(cpu, out ok);
            sCpu.Valor = Math.Min(100, v); sCpu.Valido = ok;

            v = Ler(clk, out ok);
            sClk.Valor = v * mhzBase / 100.0; sClk.Valido = ok && mhzBase > 0;

            for (int i = 0; i < threads.Length; i++)
            {
                v = Ler(threads[i], out ok);
                sThreads[i].Valor = Math.Min(100, v); sThreads[i].Valido = ok;
            }

            var m = new MEMSTATUS();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMSTATUS));
            if (GlobalMemoryStatusEx(ref m))
            {
                const double GB = 1024.0 * 1024 * 1024;
                sRamUso.Valor = (m.total - m.avail) / GB; sRamUso.Valido = true;
                sRamUso.MaxPadrao = m.total / GB;
                sRamLivre.Valor = m.avail / GB; sRamLivre.Valido = true;
                sRamPct.Valor = (m.total - m.avail) * 100.0 / m.total; sRamPct.Valido = true;
            }

            const double MB = 1024.0 * 1024;
            v = Ler(dLeit, out ok); sDLeit.Valor = v / MB; sDLeit.Valido = ok;
            v = Ler(dEscr, out ok); sDEscr.Valor = v / MB; sDEscr.Valido = ok;
            v = Ler(dOcioso, out ok); sDAtiv.Valor = Math.Max(0, 100 - Math.Min(100, v)); sDAtiv.Valido = ok;

            AtualizarRede();

            var agora = DateTime.Now;
            sHora.Texto = agora.ToString("HH:mm:ss"); sHora.Valido = true;
            sData.Texto = agora.ToString("dd/MM/yyyy"); sData.Valido = true;
        }

        void AtualizarRede()
        {
            long rx = 0, tx = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPStatistics();
                    rx += st.BytesReceived; tx += st.BytesSent;
                }
            }
            catch { sNetDown.Valido = sNetUp.Valido = false; return; }

            double seg = relNet.Elapsed.TotalSeconds;
            relNet.Restart();
            if (rx0 >= 0 && seg > 0.05)
            {
                const double MB = 1024.0 * 1024;
                sNetDown.Valor = Math.Max(0, rx - rx0) / seg / MB; sNetDown.Valido = true;
                sNetUp.Valor = Math.Max(0, tx - tx0) / seg / MB; sNetUp.Valido = true;
            }
            rx0 = rx; tx0 = tx;
        }
    }

    // ---------------------------------------------------------------- NVIDIA (nvml.dll, vem com o driver)
    public class FonteNvidia : Fonte
    {
        const string DLL = "nvml.dll";
        [DllImport(DLL, EntryPoint = "nvmlInit_v2")] static extern int NvInit();
        [DllImport(DLL, EntryPoint = "nvmlShutdown")] static extern int NvShutdown();
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetCount_v2")] static extern int NvCount(out uint n);
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] static extern int NvHandle(uint i, out IntPtr d);
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetName", CharSet = CharSet.Ansi)] static extern int NvName(IntPtr d, StringBuilder s, uint len);
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetTemperature")] static extern int NvTemp(IntPtr d, int sensor, out uint t);
        [StructLayout(LayoutKind.Sequential)] struct Util { public uint gpu, mem; }
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetUtilizationRates")] static extern int NvUtil(IntPtr d, out Util u);
        [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong total, livre, usada; }
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetMemoryInfo")] static extern int NvMem(IntPtr d, out Mem m);
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetPowerUsage")] static extern int NvPower(IntPtr d, out uint mw);
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetEnforcedPowerLimit")] static extern int NvPowerLimit(IntPtr d, out uint mw);
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetClockInfo")] static extern int NvClock(IntPtr d, int tipo, out uint mhz);
        [DllImport(DLL, EntryPoint = "nvmlDeviceGetFanSpeed")] static extern int NvFan(IntPtr d, out uint pct);

        class Gpu
        {
            public IntPtr H;
            public Sensor Uso, UsoMem, Temp, Vram, VramPct, Pot, PotPct, Clock, ClockMem, Fan;
        }
        readonly List<Gpu> gpus = new List<Gpu>();

        public FonteNvidia() { Nome = "NVIDIA"; Dica = "nenhuma placa NVIDIA encontrada"; }

        public override void Iniciar()
        {
            if (NvInit() != 0) return;
            uint n;
            if (NvCount(out n) != 0) return;
            for (uint i = 0; i < n; i++)
            {
                IntPtr h;
                if (NvHandle(i, out h) != 0) continue;
                var sb = new StringBuilder(96);
                string nome = NvName(h, sb, 96) == 0 ? sb.ToString() : "GPU " + i;
                nome = nome.Replace("NVIDIA ", "");
                string p = "nv" + i + ".";
                var g = new Gpu { H = h };
                g.Uso = Novo(p + "uso", "GPU uso", nome, "%", 0, 100);
                g.UsoMem = Novo(p + "usomem", "GPU controlador de memória", nome, "%", 0, 100);
                g.Temp = Novo(p + "temp", "GPU temperatura", nome, "°C", 0, 100);
                g.Clock = Novo(p + "clock", "GPU clock", nome, "MHz", 0, 0);
                g.ClockMem = Novo(p + "clockmem", "Memória clock", nome, "MHz", 0, 0);
                g.Vram = Novo(p + "vram", "VRAM em uso", nome, "GB", 2, 0);
                g.VramPct = Novo(p + "vrampct", "VRAM uso", nome, "%", 0, 100);
                g.Pot = Novo(p + "pot", "GPU potência", nome, "W", 0, 0);
                g.PotPct = Novo(p + "potpct", "GPU potência (do limite)", nome, "%", 0, 100);
                g.Fan = Novo(p + "fan", "GPU ventoinha", nome, "%", 0, 100);
                gpus.Add(g);
            }
            Ativa = gpus.Count > 0;
        }

        public override void Atualizar()
        {
            foreach (var g in gpus)
            {
                Util u; Mem m; uint v, lim;
                bool ok = NvUtil(g.H, out u) == 0;
                g.Uso.Valor = u.gpu; g.Uso.Valido = ok;
                g.UsoMem.Valor = u.mem; g.UsoMem.Valido = ok;

                ok = NvTemp(g.H, 0, out v) == 0; g.Temp.Valor = v; g.Temp.Valido = ok;
                ok = NvClock(g.H, 0, out v) == 0; g.Clock.Valor = v; g.Clock.Valido = ok;
                ok = NvClock(g.H, 2, out v) == 0; g.ClockMem.Valor = v; g.ClockMem.Valido = ok;

                ok = NvMem(g.H, out m) == 0;
                const double GB = 1024.0 * 1024 * 1024;
                g.Vram.Valor = m.usada / GB; g.Vram.Valido = ok;
                if (ok) g.Vram.MaxPadrao = m.total / GB;
                g.VramPct.Valor = m.total > 0 ? m.usada * 100.0 / m.total : 0; g.VramPct.Valido = ok && m.total > 0;

                ok = NvPower(g.H, out v) == 0; g.Pot.Valor = v / 1000.0; g.Pot.Valido = ok;
                bool okLim = NvPowerLimit(g.H, out lim) == 0 && lim > 0;
                if (okLim) g.Pot.MaxPadrao = lim / 1000.0;
                g.PotPct.Valor = okLim ? v * 100.0 / lim : 0; g.PotPct.Valido = ok && okLim;

                ok = NvFan(g.H, out v) == 0; g.Fan.Valor = v; g.Fan.Valido = ok;
            }
        }

        public override void Fechar()
        {
            if (gpus.Count > 0) { try { NvShutdown(); } catch { } }
        }
    }

    // ---------------------------------------------------------------- HWiNFO (memória compartilhada)
    public class FonteHwinfo : Fonte
    {
        const int ASSINATURA = 0x53695748;  // "HWiS"
        IntPtr hMap, view;
        long ultimoPoll;
        DateTime ultimaMudanca, proximaTentativa;
        int geracao;
        readonly Dictionary<string, Sensor> mapa = new Dictionary<string, Sensor>();
        readonly Dictionary<Sensor, int> visto = new Dictionary<Sensor, int>();

        public FonteHwinfo()
        {
            Nome = "HWiNFO";
            Dica = "abra o HWiNFO (modo Sensors) com \"Shared Memory Support\" ligado";
        }

        public override void Iniciar() { Abrir(); }

        void Abrir()
        {
            hMap = Nativo.OpenFileMapping(Nativo.FILE_MAP_READ, false, @"Global\HWiNFO_SENS_SM2");
            if (hMap == IntPtr.Zero) return;
            view = Nativo.MapViewOfFile(hMap, Nativo.FILE_MAP_READ, 0, 0, UIntPtr.Zero);
            if (view == IntPtr.Zero) { Nativo.CloseHandle(hMap); hMap = IntPtr.Zero; return; }
            ultimoPoll = 0;
            ultimaMudanca = DateTime.Now;
        }

        void FecharMapa()
        {
            if (view != IntPtr.Zero) Nativo.UnmapViewOfFile(view);
            if (hMap != IntPtr.Zero) Nativo.CloseHandle(hMap);
            view = hMap = IntPtr.Zero;
            Ativa = false;
            Invalidar();
        }

        static int Casas(int tipo)
        {
            switch (tipo)
            {
                case 2: return 3;   // tensão
                case 4: return 2;   // corrente
                case 5: return 1;   // potência
                case 8: return 1;   // outros
                default: return 0;  // temperatura, ventoinha, clock, uso
            }
        }

        public override void Atualizar()
        {
            if (view == IntPtr.Zero)
            {
                if (DateTime.Now < proximaTentativa) return;
                proximaTentativa = DateTime.Now.AddSeconds(5);
                Abrir();
                if (view == IntPtr.Zero) return;
            }

            if (Marshal.ReadInt32(view, 0) != ASSINATURA) { FecharMapa(); return; }

            // HWiNFO fechado ou com a memória compartilhada vencida: o poll para de andar
            long poll = Marshal.ReadInt64(view, 12);
            if (poll != ultimoPoll) { ultimoPoll = poll; ultimaMudanca = DateTime.Now; }
            else if ((DateTime.Now - ultimaMudanca).TotalSeconds > 10)
            {
                FecharMapa();
                proximaTentativa = DateTime.Now.AddSeconds(5);
                return;
            }
            Ativa = true;

            int offS = Marshal.ReadInt32(view, 20), tamS = Marshal.ReadInt32(view, 24), numS = Marshal.ReadInt32(view, 28);
            int offR = Marshal.ReadInt32(view, 32), tamR = Marshal.ReadInt32(view, 36), numR = Marshal.ReadInt32(view, 40);
            if (numS < 0 || numS > 4096 || numR < 0 || numR > 65536 || tamS < 264 || tamR < 316) return;

            var idS = new string[numS];
            var nomeS = new string[numS];
            for (int i = 0; i < numS; i++)
            {
                IntPtr p = Nativo.Mais(view, offS + (long)i * tamS);
                idS[i] = ((uint)Marshal.ReadInt32(p, 0)).ToString("X") + "." + Marshal.ReadInt32(p, 4);
                string n = tamS >= 392 ? Nativo.Utf8(Nativo.Mais(p, 264), 128) : "";
                if (n.Length == 0) n = Nativo.Ansi(Nativo.Mais(p, 136), 128);
                if (n.Length == 0) n = Nativo.Ansi(Nativo.Mais(p, 8), 128);
                nomeS[i] = n;
            }

            geracao++;
            for (int r = 0; r < numR; r++)
            {
                IntPtr p = Nativo.Mais(view, offR + (long)r * tamR);
                int tipo = Marshal.ReadInt32(p, 0);
                int si = Marshal.ReadInt32(p, 4);
                if (si < 0 || si >= numS) continue;
                uint rid = (uint)Marshal.ReadInt32(p, 8);
                string id = "hw." + idS[si] + "." + rid.ToString("X");

                Sensor s;
                if (!mapa.TryGetValue(id, out s))
                {
                    string rot = tamR >= 460 ? Nativo.Utf8(Nativo.Mais(p, 316), 128) : "";
                    if (rot.Length == 0) rot = Nativo.Ansi(Nativo.Mais(p, 140), 128);
                    if (rot.Length == 0) rot = Nativo.Ansi(Nativo.Mais(p, 12), 128);
                    string un = tamR >= 460 ? Nativo.Utf8(Nativo.Mais(p, 444), 16) : "";
                    if (un.Length == 0) un = Nativo.Ansi(Nativo.Mais(p, 268), 16);
                    double max = (tipo == 1 || (tipo == 7 && un == "%")) ? 100 : 0;
                    s = Novo(id, rot, nomeS[si], un, Casas(tipo), max);
                    s.Tipo = tipo;
                    mapa[id] = s;
                }
                s.Valor = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 284));
                s.Valido = true;
                visto[s] = geracao;
            }

            // leituras que sumiram (sensor desligado no HWiNFO)
            foreach (var s in Sensores)
            {
                int g;
                if (!visto.TryGetValue(s, out g) || g != geracao) s.Valido = false;
            }
        }

        public override void Fechar() { FecharMapa(); }
    }

    // ---------------------------------------------------------------- RivaTuner Statistics Server (FPS e texto dentro do jogo)
    public class FonteRtss : Fonte
    {
        const int ASSINATURA = 0x52545353;  // "RTSS"
        const string DONO = "MonitorDesempenho";
        IntPtr hMap, view;
        bool podeEscrever;
        DateTime proximaTentativa;
        Sensor sFps, sFt, sApp;
        int[] ultT1 = new int[0];
        DateTime[] mudouEm = new DateTime[0];

        public FonteRtss()
        {
            Nome = "RivaTuner (RTSS)";
            Dica = "abra o RivaTuner Statistics Server (vem com o MSI Afterburner)";
        }

        public override void Iniciar()
        {
            sFps = Novo("rtss.fps", "FPS", "Jogo", "FPS", 0, 0);
            sFt = Novo("rtss.ft", "Frametime", "Jogo", "ms", 1, 0);
            sApp = Novo("rtss.app", "Programa 3D", "Jogo", "", 0, 0);
            Abrir();
        }

        void Abrir()
        {
            podeEscrever = true;
            hMap = Nativo.OpenFileMapping(Nativo.FILE_MAP_ALL_ACCESS, false, "RTSSSharedMemoryV2");
            if (hMap == IntPtr.Zero)
            {
                podeEscrever = false;
                hMap = Nativo.OpenFileMapping(Nativo.FILE_MAP_READ, false, "RTSSSharedMemoryV2");
            }
            if (hMap == IntPtr.Zero) return;
            view = Nativo.MapViewOfFile(hMap, podeEscrever ? Nativo.FILE_MAP_ALL_ACCESS : Nativo.FILE_MAP_READ, 0, 0, UIntPtr.Zero);
            if (view == IntPtr.Zero || Marshal.ReadInt32(view, 0) != ASSINATURA) FecharMapa();
        }

        void FecharMapa()
        {
            if (view != IntPtr.Zero) Nativo.UnmapViewOfFile(view);
            if (hMap != IntPtr.Zero) Nativo.CloseHandle(hMap);
            view = hMap = IntPtr.Zero;
            Ativa = false;
            if (sFps != null) Invalidar();
        }

        int Ler(int off) { return Marshal.ReadInt32(view, off); }

        public override void Atualizar()
        {
            if (view == IntPtr.Zero)
            {
                if (DateTime.Now < proximaTentativa) return;
                proximaTentativa = DateTime.Now.AddSeconds(5);
                Abrir();
                if (view == IntPtr.Zero) return;
            }
            if (Ler(0) != ASSINATURA) { FecharMapa(); return; }
            Ativa = true;

            int tamE = Ler(8), offE = Ler(12), numE = Ler(16);
            if (numE <= 0 || numE > 4096 || tamE < 284) return;
            if (ultT1.Length != numE) { ultT1 = new int[numE]; mudouEm = new DateTime[numE]; }

            uint fg;
            Nativo.GetWindowThreadProcessId(Nativo.GetForegroundWindow(), out fg);
            var agora = DateTime.Now;
            int melhor = -1;
            DateTime melhorT = DateTime.MinValue;
            for (int i = 0; i < numE; i++)
            {
                IntPtr p = Nativo.Mais(view, offE + (long)i * tamE);
                int pid = Marshal.ReadInt32(p, 0);
                if (pid == 0) continue;
                int t1 = Marshal.ReadInt32(p, 272);
                if (t1 != ultT1[i]) { ultT1[i] = t1; mudouEm[i] = agora; }
                if ((agora - mudouEm[i]).TotalSeconds > 3) continue;  // programa parou de desenhar
                if ((uint)pid == fg) { melhor = i; break; }
                if (mudouEm[i] > melhorT) { melhor = i; melhorT = mudouEm[i]; }
            }

            if (melhor < 0) { Invalidar(); return; }
            IntPtr e = Nativo.Mais(view, offE + (long)melhor * tamE);
            int t0 = Marshal.ReadInt32(e, 268), tt1 = Marshal.ReadInt32(e, 272), quadros = Marshal.ReadInt32(e, 276);
            int dt = tt1 - t0;
            sFps.Valido = dt > 0;
            if (dt > 0) sFps.Valor = 1000.0 * quadros / dt;
            sFt.Valor = (uint)Marshal.ReadInt32(e, 280) / 1000.0;
            sFt.Valido = sFt.Valor > 0;
            sApp.Texto = Path.GetFileNameWithoutExtension(Nativo.Ansi(Nativo.Mais(e, 4), 260));
            sApp.Valido = true;
        }

        // Escreve o texto no OSD do RTSS (aparece dentro do jogo, inclusive em tela cheia exclusiva).
        public void EscreverOsd(string texto)
        {
            if (view == IntPtr.Zero || !podeEscrever || Ler(0) != ASSINATURA) return;
            int ver = Ler(4), tamE = Ler(20), offE = Ler(24), numE = Ler(28);
            if (numE <= 1 || numE > 256 || tamE < 512) return;

            IntPtr slot = AcharSlot(offE, tamE, numE, true);
            if (slot == IntPtr.Zero) return;

            int limite = ver >= 0x00020007 ? 4096 : 256;
            IntPtr destino = ver >= 0x00020007 ? Nativo.Mais(slot, 512) : slot;
            var b = Encoding.Default.GetBytes(texto);
            int n = Math.Min(b.Length, limite - 1);
            Marshal.Copy(b, 0, destino, n);
            Marshal.WriteByte(destino, n, 0);
            Marshal.WriteInt32(view, 32, Ler(32) + 1);  // dwOSDFrame: avisa que mudou
        }

        public void LimparOsd()
        {
            if (view == IntPtr.Zero || !podeEscrever || Ler(0) != ASSINATURA) return;
            int tamE = Ler(20), offE = Ler(24), numE = Ler(28);
            if (numE <= 1 || numE > 256 || tamE < 512) return;
            IntPtr slot = AcharSlot(offE, tamE, numE, false);
            if (slot == IntPtr.Zero) return;
            int n = Math.Min(tamE, 512 + 4096);
            Marshal.Copy(new byte[n], 0, slot, n);
            Marshal.WriteInt32(view, 32, Ler(32) + 1);
        }

        IntPtr AcharSlot(int offE, int tamE, int numE, bool criar)
        {
            // a posição 0 é do próprio RTSS
            for (int passo = 0; passo < (criar ? 2 : 1); passo++)
            {
                for (int i = 1; i < numE; i++)
                {
                    IntPtr p = Nativo.Mais(view, offE + (long)i * tamE);
                    string dono = Nativo.Ansi(Nativo.Mais(p, 256), 256);
                    if (passo == 0 && dono == DONO) return p;
                    if (passo == 1 && dono.Length == 0)
                    {
                        var b = Encoding.ASCII.GetBytes(DONO);
                        Marshal.Copy(b, 0, Nativo.Mais(p, 256), b.Length);
                        Marshal.WriteByte(p, 256 + b.Length, 0);
                        return p;
                    }
                }
            }
            return IntPtr.Zero;
        }

        public override void Fechar()
        {
            try { LimparOsd(); } catch { }
            FecharMapa();
        }
    }

    // ---------------------------------------------------------------- junta as fontes e atualiza numa thread separada
    public class Hub
    {
        public readonly object Trava = new object();
        public readonly List<Fonte> Fontes = new List<Fonte>();
        public readonly Dictionary<string, Sensor> PorId = new Dictionary<string, Sensor>();
        public readonly FonteRtss Rtss = new FonteRtss();
        public volatile int Intervalo = 1000;
        public volatile int Versao;
        public event Action Atualizado;

        Thread th;
        volatile bool rodando;
        readonly AutoResetEvent acordar = new AutoResetEvent(false);

        public Hub()
        {
            Fontes.Add(new FonteWindows());
            Fontes.Add(new FonteNvidia());
            Fontes.Add(new FonteHwinfo());
            Fontes.Add(Rtss);
        }

        public Sensor Achar(string id)
        {
            Sensor s;
            return id != null && PorId.TryGetValue(id, out s) ? s : null;
        }

        // temperatura da CPU vinda do HWiNFO (o Windows sozinho não informa)
        public string AcharTempCpu()
        {
            return AcharHwinfo(1, "cpu", new[] { "cpu package", "pacote da cpu", "pacote de cpu", "pacote do cpu", "cpu (tctl" })
                ?? AcharHwinfo(1, "cpu", new[] { "core max", "núcleo máx", "nucleo max", "máx. do núcleo" });
        }

        public string AcharPotCpu()
        {
            return AcharHwinfo(5, "cpu", new[] { "cpu package power", "potência do pacote da cpu", "potência do pacote", "potência total da cpu", "cpu ppt" });
        }

        // algumas placas não informam a potência pelo NVML; o HWiNFO costuma ter
        public string AcharPotGpu()
        {
            var nv = Achar("nv0.pot");
            if (nv != null && nv.Valido) return nv.Id;
            return AcharHwinfo(5, "gpu", new[] { "gpu power", "potência (total)", "power (total)", "board power" });
        }

        // procura no HWiNFO uma leitura do tipo dado, num sensor cujo nome contém "grupo",
        // com rótulo contendo um dos textos (inglês ou português)
        string AcharHwinfo(int tipo, string grupo, string[] rotulos)
        {
            foreach (var r in rotulos)
                foreach (var f in Fontes)
                {
                    if (!(f is FonteHwinfo)) continue;
                    foreach (var s in f.Sensores)
                        if (s.Tipo == tipo && s.Valido && s.Grupo.ToLowerInvariant().Contains(grupo) &&
                            s.Nome.ToLowerInvariant().Contains(r))
                            return s.Id;
                }
            return null;
        }

        public void Iniciar()
        {
            rodando = true;
            th = new Thread(Laco);
            th.IsBackground = true;
            th.Name = "Sensores";
            th.Start();
        }

        void Laco()
        {
            lock (Trava)
            {
                foreach (var f in Fontes)
                {
                    try { f.Iniciar(); }
                    catch { f.Ativa = false; }
                }
            }
            while (rodando)
            {
                var sw = Stopwatch.StartNew();
                lock (Trava)
                {
                    bool mudou = false;
                    foreach (var f in Fontes)
                    {
                        try { f.Atualizar(); } catch { }
                        if (f.Mudou) { mudou = true; f.Mudou = false; }
                    }
                    if (mudou)
                    {
                        PorId.Clear();
                        foreach (var f in Fontes)
                            foreach (var s in f.Sensores) PorId[s.Id] = s;
                        Versao++;
                    }
                    foreach (var f in Fontes)
                        foreach (var s in f.Sensores) s.Empurrar();
                }
                var h = Atualizado;
                if (h != null) { try { h(); } catch { } }
                int resto = Intervalo - (int)sw.ElapsedMilliseconds;
                acordar.WaitOne(Math.Max(50, resto));
            }
            lock (Trava)
            {
                foreach (var f in Fontes) { try { f.Fechar(); } catch { } }
            }
        }

        public void Parar()
        {
            rodando = false;
            acordar.Set();
            if (th != null) th.Join(3000);
        }
    }
}
