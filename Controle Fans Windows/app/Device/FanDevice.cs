using System.Globalization;
using System.IO.Ports;

namespace FanControl.Device;

public sealed class DeviceStatus
{
    public bool HostMode { get; init; }
    public double[] CaseTemps { get; init; } = [];
    public int[] Rpm { get; init; } = [];
    public int[] Duty { get; init; } = [];
    public DateTime Time { get; init; } = DateTime.Now;
}

/// <summary>
/// Conexao serial com a placa. Procura a porta sozinha (envia HELLO e espera a
/// resposta), le os status em uma thread propria e reconecta se o cabo cair.
/// </summary>
public sealed class FanDevice : IDisposable
{
    private const int Baud = 115200;
    private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(5);

    private readonly Thread _thread;
    private readonly object _writeLock = new();
    private volatile bool _stop;
    private SerialPort? _port;
    private DateTime _lastLine;

    public string? PreferredPort { get; set; }
    public string? PortName { get; private set; }
    public string Board { get; private set; } = "";
    public int FanCount { get; private set; }
    public bool Connected => _port != null;
    public DeviceStatus? LastStatus { get; private set; }

    public event Action? ConnectionChanged;
    public event Action<DeviceStatus>? StatusReceived;
    public event Action<string>? Log;

    public FanDevice()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "FanDevice" };
    }

    public void Start() => _thread.Start();

    public void SendDuties(IReadOnlyList<int> duties)
    {
        if (duties.Count == 0) return;
        Send("P " + string.Join(' ', duties.Select(d => Math.Clamp(d, 0, 100))));
    }

    public void ReleaseToFailsafe() => Send("F");
    public void RescanSensors() => Send("SCAN");

    public void Reconnect()
    {
        Disconnect("reconexao solicitada");
    }

    private void Send(string line)
    {
        lock (_writeLock)
        {
            try { _port?.Write(line + "\n"); }
            catch (Exception ex) { Log?.Invoke("Erro ao enviar: " + ex.Message); }
        }
    }

    // -----------------------------------------------------------------------
    private void Run()
    {
        while (!_stop)
        {
            if (_port == null)
            {
                if (!TryConnect()) { Sleep(2000); continue; }
            }

            try
            {
                string line = _port!.ReadLine().Trim();
                _lastLine = DateTime.Now;
                HandleLine(line);
            }
            catch (TimeoutException)
            {
                if (DateTime.Now - _lastLine > StatusTimeout) Disconnect("placa parou de responder");
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                Disconnect("porta perdida: " + ex.Message);
            }
        }
        Disconnect(null);
    }

    private void Sleep(int ms)
    {
        for (int i = 0; i < ms / 100 && !_stop; i++) Thread.Sleep(100);
    }

    private bool TryConnect()
    {
        var ports = SerialPort.GetPortNames().Distinct().ToList();
        if (PreferredPort != null && ports.Remove(PreferredPort)) ports.Insert(0, PreferredPort);

        foreach (var name in ports)
        {
            if (_stop) return false;
            var p = Probe(name);
            if (p == null) continue;
            lock (_writeLock) _port = p;
            PortName = name;
            _lastLine = DateTime.Now;
            Log?.Invoke($"Conectado em {name} ({Board}, {FanCount} fans)");
            ConnectionChanged?.Invoke();
            return true;
        }
        return false;
    }

    private SerialPort? Probe(string name)
    {
        var p = new SerialPort(name, Baud)
        {
            NewLine = "\n",
            ReadTimeout = 300,
            WriteTimeout = 500,
            // DTR/RTS desligados: nao resetar o ESP32 nem prende-lo no modo de gravacao
            DtrEnable = false,
            RtsEnable = false,
        };
        try
        {
            p.Open();
            p.DiscardInBuffer();
            // Nano pode reiniciar ao abrir a porta: tenta por ate ~3 s
            var until = DateTime.Now.AddSeconds(3);
            while (DateTime.Now < until && !_stop)
            {
                p.Write("HELLO\n");
                var lineUntil = DateTime.Now.AddMilliseconds(400);
                while (DateTime.Now < lineUntil)
                {
                    string line;
                    try { line = p.ReadLine().Trim(); }
                    catch (TimeoutException) { break; }
                    // HELLO FANCTRL <versao> <placa> <fans> <sensores>
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 5 && parts[0] == "HELLO" && parts[1] == "FANCTRL")
                    {
                        Board = parts[3];
                        FanCount = int.Parse(parts[4], CultureInfo.InvariantCulture);
                        p.ReadTimeout = 2000;
                        return p;
                    }
                }
            }
        }
        catch (Exception) { /* porta ocupada ou nao e a placa */ }
        try { p.Dispose(); } catch { }
        return null;
    }

    private void Disconnect(string? reason)
    {
        SerialPort? p;
        lock (_writeLock) { p = _port; _port = null; }
        if (p == null) return;
        try { p.Dispose(); } catch { }
        LastStatus = null;
        if (reason != null) Log?.Invoke("Desconectado: " + reason);
        ConnectionChanged?.Invoke();
    }

    private void HandleLine(string line)
    {
        if (line.StartsWith("S "))
        {
            var st = ParseStatus(line);
            if (st != null)
            {
                LastStatus = st;
                StatusReceived?.Invoke(st);
            }
        }
        else if (line.Length > 0)
        {
            Log?.Invoke("Placa: " + line);
        }
    }

    /// <summary>S H;T=25.31,nan;R=1200,0,0;P=40,40,40</summary>
    public static DeviceStatus? ParseStatus(string line)
    {
        try
        {
            var fields = line[2..].Split(';');
            bool host = fields[0] == "H";
            double[] temps = [];
            int[] rpm = [], duty = [];
            foreach (var f in fields.Skip(1))
            {
                int eq = f.IndexOf('=');
                if (eq < 0) continue;
                var key = f[..eq];
                var vals = f[(eq + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries);
                switch (key)
                {
                    case "T":
                        temps = vals.Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
                        break;
                    case "R": rpm = vals.Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray(); break;
                    case "P": duty = vals.Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray(); break;
                }
            }
            return new DeviceStatus { HostMode = host, CaseTemps = temps, Rpm = rpm, Duty = duty };
        }
        catch (FormatException) { return null; }
        catch (ArgumentException) { return null; }
    }

    public void Dispose()
    {
        // Devolve o controle para a placa antes de fechar
        if (Connected) ReleaseToFailsafe();
        _stop = true;
        if (_thread.IsAlive) _thread.Join(3000);
    }
}
