using System.Text.Json;
using System.Text.Json.Serialization;

namespace FanControl.Logic;

public enum FanMode { Curve, Fixed }

public sealed class CurvePoint
{
    public double Temp { get; set; }
    public double Duty { get; set; }
    public CurvePoint() { }
    public CurvePoint(double temp, double duty) { Temp = temp; Duty = duty; }
}

public sealed class FanConfig
{
    public string Name { get; set; } = "Fan";
    public FanMode Mode { get; set; } = FanMode.Curve;
    public int FixedDuty { get; set; } = 50;

    /// <summary>
    /// Fonte de temperatura: "case:max", "case:0".., "cpu", "gpu", "cpugpu", "all",
    /// ou "lhm:&lt;identificador&gt;" para qualquer sensor do LibreHardwareMonitor.
    /// </summary>
    public string Source { get; set; } = "cpugpu";

    public List<CurvePoint> Curve { get; set; } = DefaultCurve();
    public int MinDuty { get; set; } = 20;
    public bool StopBelowMin { get; set; }
    public double Hysteresis { get; set; } = 2.0;
    public double RampUp { get; set; } = 15;    // %/s
    public double RampDown { get; set; } = 4;   // %/s

    public static List<CurvePoint> DefaultCurve() =>
    [
        new(30, 25), new(45, 35), new(60, 55), new(72, 80), new(82, 100),
    ];
}

public sealed class AppConfig
{
    public string? Port { get; set; }
    public int IntervalMs { get; set; } = 1000;
    public bool StartMinimized { get; set; }
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>Acima destes limites todas as fans vao a 100%.</summary>
    public double CriticalCpuGpu { get; set; } = 90;
    public double CriticalCase { get; set; } = 55;

    public List<FanConfig> Fans { get; set; } = [];

    [JsonIgnore]
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FanControlUSB");

    [JsonIgnore]
    public static string FilePath => Path.Combine(Folder, "config.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), JsonOpts) ?? new AppConfig();
        }
        catch { /* arquivo corrompido: comeca do zero */ }
        return new AppConfig();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
        File.Move(tmp, FilePath, true);
    }

    public void EnsureFans(int count)
    {
        while (Fans.Count < count) Fans.Add(new FanConfig { Name = $"Fan {Fans.Count + 1}" });
    }
}
