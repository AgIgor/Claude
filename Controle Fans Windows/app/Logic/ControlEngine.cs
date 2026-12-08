using FanControl.Device;
using FanControl.Sensors;

namespace FanControl.Logic;

public sealed class Snapshot
{
    public DateTime Time { get; init; }
    public bool Connected { get; init; }
    public bool DeviceHostMode { get; init; }
    public bool Critical { get; init; }
    public double CpuTemp { get; init; }
    public double CpuLoad { get; init; }
    public double GpuTemp { get; init; }
    public double GpuLoad { get; init; }
    public double[] CaseTemps { get; init; } = [];
    public int[] Rpm { get; init; } = [];
    public int[] Duty { get; init; } = [];
    public double[] SourceTemps { get; init; } = [];
    public IReadOnlyList<TempSensorInfo> AllTemps { get; init; } = [];
}

/// <summary>Laco de controle: le sensores, calcula as curvas e envia para a placa.</summary>
public sealed class ControlEngine : IDisposable
{
    private readonly AppConfig _cfg;
    private readonly Thread _thread;
    private volatile bool _stop;
    private readonly List<FanState> _states = [];
    private readonly object _lock = new();

    public PcSensors Sensors { get; } = new();
    public FanDevice Device { get; } = new();
    public Snapshot? Last { get; private set; }

    /// <summary>Disparado na thread de controle a cada ciclo.</summary>
    public event Action<Snapshot>? Updated;

    public ControlEngine(AppConfig cfg)
    {
        _cfg = cfg;
        Device.PreferredPort = cfg.Port;
        Device.ConnectionChanged += () =>
        {
            if (!Device.Connected) return;
            lock (_lock)
            {
                _cfg.Port = Device.PortName;
                _cfg.EnsureFans(Device.FanCount);
                _states.Clear();
            }
        };
        _thread = new Thread(Run) { IsBackground = true, Name = "ControlEngine" };
    }

    /// <summary>Use ao alterar a configuracao pela interface.</summary>
    public object ConfigLock => _lock;

    public void Start()
    {
        Device.Start();
        _thread.Start();
    }

    private void Run()
    {
        Sensors.Open();
        var last = DateTime.Now;
        while (!_stop)
        {
            var now = DateTime.Now;
            double dt = Math.Clamp((now - last).TotalSeconds, 0.05, 5);
            last = now;
            try { Tick(dt); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }

            int wait = Math.Max(200, _cfg.IntervalMs - (int)(DateTime.Now - now).TotalMilliseconds);
            for (int i = 0; i < wait / 50 && !_stop; i++) Thread.Sleep(50);
        }
    }

    private void Tick(double dt)
    {
        Sensors.Update();
        var st = Device.LastStatus;
        var caseTemps = st?.CaseTemps ?? [];
        int fanCount = Device.Connected ? Device.FanCount : _cfg.Fans.Count;

        int[] duties;
        double[] srcTemps;
        bool critical;
        lock (_lock)
        {
            _cfg.EnsureFans(fanCount);
            while (_states.Count < fanCount) _states.Add(new FanState());

            critical = Over(Sensors.CpuTemp, _cfg.CriticalCpuGpu) || Over(Sensors.GpuTemp, _cfg.CriticalCpuGpu)
                       || caseTemps.Any(t => Over(t, _cfg.CriticalCase));

            duties = new int[fanCount];
            srcTemps = new double[fanCount];
            for (int i = 0; i < fanCount; i++)
            {
                var fc = _cfg.Fans[i];
                srcTemps[i] = ResolveSource(fc.Source, caseTemps);
                duties[i] = FanController.Compute(fc, _states[i], srcTemps[i], dt, critical);
            }
        }

        if (Device.Connected) Device.SendDuties(duties);

        var snap = new Snapshot
        {
            Time = DateTime.Now,
            Connected = Device.Connected,
            DeviceHostMode = st?.HostMode ?? false,
            Critical = critical,
            CpuTemp = Sensors.CpuTemp,
            CpuLoad = Sensors.CpuLoad,
            GpuTemp = Sensors.GpuTemp,
            GpuLoad = Sensors.GpuLoad,
            CaseTemps = caseTemps,
            Rpm = st?.Rpm ?? new int[fanCount],
            Duty = duties,
            SourceTemps = srcTemps,
            AllTemps = Sensors.AllTemps,
        };
        Last = snap;
        Updated?.Invoke(snap);
    }

    private static bool Over(double v, double limit) => !double.IsNaN(v) && v >= limit;

    public double ResolveSource(string source, double[] caseTemps)
    {
        static double Max(IEnumerable<double> v)
        {
            var ok = v.Where(x => !double.IsNaN(x)).ToList();
            return ok.Count > 0 ? ok.Max() : double.NaN;
        }

        switch (source)
        {
            case "cpu": return Sensors.CpuTemp;
            case "gpu": return Sensors.GpuTemp;
            case "cpugpu": return Max([Sensors.CpuTemp, Sensors.GpuTemp]);
            case "all": return Max(caseTemps.Append(Sensors.CpuTemp).Append(Sensors.GpuTemp));
            case "case:max": return Max(caseTemps);
        }
        if (source.StartsWith("case:") && int.TryParse(source[5..], out int idx))
            return idx < caseTemps.Length ? caseTemps[idx] : double.NaN;
        if (source.StartsWith("lhm:"))
        {
            var id = source[4..];
            var s = Sensors.AllTemps.FirstOrDefault(t => t.Id == id);
            return s?.Value ?? double.NaN;
        }
        return double.NaN;
    }

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive) _thread.Join(3000);
        Device.Dispose();
        Sensors.Dispose();
    }
}
