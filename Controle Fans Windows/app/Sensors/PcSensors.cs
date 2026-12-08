using LibreHardwareMonitor.Hardware;

namespace FanControl.Sensors;

public sealed record TempSensorInfo(string Id, string Label, double Value);

/// <summary>
/// Temperatura e uso de CPU/GPU via LibreHardwareMonitor.
/// Temperatura de CPU so aparece com o app rodando como administrador.
/// </summary>
public sealed class PcSensors : IDisposable
{
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMotherboardEnabled = true,
        IsStorageEnabled = true,
    };
    private bool _open;

    public double CpuTemp { get; private set; } = double.NaN;
    public double CpuLoad { get; private set; } = double.NaN;
    public double GpuTemp { get; private set; } = double.NaN;
    public double GpuLoad { get; private set; } = double.NaN;
    public string CpuName { get; private set; } = "CPU";
    public string GpuName { get; private set; } = "GPU";

    /// <summary>Todas as temperaturas encontradas (para usar como fonte de uma fan).</summary>
    public IReadOnlyList<TempSensorInfo> AllTemps { get; private set; } = [];

    public string? Error { get; private set; }

    public void Open()
    {
        try
        {
            _computer.Open();
            _open = true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    public void Update()
    {
        if (!_open) return;
        var all = new List<TempSensorInfo>();
        double cpuT = double.NaN, cpuL = double.NaN, gpuT = double.NaN, gpuL = double.NaN;
        int gpuRank = -1;

        foreach (var hw in _computer.Hardware)
        {
            try { hw.Update(); foreach (var sub in hw.SubHardware) sub.Update(); }
            catch { continue; }

            var sensors = hw.Sensors.Concat(hw.SubHardware.SelectMany(s => s.Sensors)).ToList();
            foreach (var s in sensors)
                if (s.SensorType == SensorType.Temperature && s.Value is float v && v > 0 && v < 150)
                    all.Add(new TempSensorInfo(s.Identifier.ToString(), $"{hw.Name} / {s.Name}", v));

            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    CpuName = hw.Name;
                    cpuT = PickCpuTemp(sensors);
                    cpuL = Find(sensors, SensorType.Load, "CPU Total");
                    break;

                case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel:
                    // Prefere placa dedicada a integrada
                    int rank = hw.HardwareType == HardwareType.GpuIntel ? 0 : 1;
                    if (rank <= gpuRank) break;
                    double t = Find(sensors, SensorType.Temperature, "GPU Core");
                    if (double.IsNaN(t)) t = MaxOf(sensors, SensorType.Temperature);
                    double l = Find(sensors, SensorType.Load, "GPU Core");
                    if (double.IsNaN(t) && double.IsNaN(l)) break;
                    gpuRank = rank;
                    GpuName = hw.Name;
                    gpuT = t;
                    gpuL = l;
                    break;
            }
        }

        CpuTemp = cpuT; CpuLoad = cpuL; GpuTemp = gpuT; GpuLoad = gpuL;
        AllTemps = all;
    }

    private static double PickCpuTemp(List<ISensor> sensors)
    {
        foreach (var name in new[] { "Core (Tctl/Tdie)", "CPU Package", "Package", "Core (Tdie)", "Core (Tctl)", "Core Max", "Core Average" })
        {
            double v = Find(sensors, SensorType.Temperature, name);
            if (!double.IsNaN(v)) return v;
        }
        return MaxOf(sensors, SensorType.Temperature);
    }

    private static double Find(List<ISensor> sensors, SensorType type, string name)
    {
        var s = sensors.FirstOrDefault(x => x.SensorType == type && x.Name == name && x.Value.HasValue);
        return s?.Value is float v && (type != SensorType.Temperature || v > 0) ? v : double.NaN;
    }

    private static double MaxOf(List<ISensor> sensors, SensorType type)
    {
        var vals = sensors.Where(x => x.SensorType == type && x.Value is > 0 and < 150).Select(x => (double)x.Value!.Value).ToList();
        return vals.Count > 0 ? vals.Max() : double.NaN;
    }

    public void Dispose()
    {
        if (_open) { try { _computer.Close(); } catch { } }
        _open = false;
    }
}
