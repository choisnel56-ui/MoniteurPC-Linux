using System.Text;

namespace MoniteurPC.Sensors;

/// <summary>Rassemble toutes les mesures. Tout est lu dans /proc et /sys, plus NVML pour les cartes NVIDIA.</summary>
public sealed class SensorReader
{
    private readonly object _lock = new();
    private readonly CpuReader _cpu = new();
    private readonly SystemReader _sys = new();
    private readonly NvidiaGpu _nvidia = new();
    private readonly AmdGpu _amd;

    public SensorReader()
    {
        // NVIDIA en priorité (carte dédiée) ; sinon carte AMD.
        _amd = _nvidia.Available ? null! : new AmdGpu();
    }

    public Snapshot Read()
    {
        lock (_lock)
        {
            var s = new Snapshot();
            _cpu.Read(s);
            if (_nvidia.Available) _nvidia.Read(s);
            else _amd.Read(s);
            _sys.Read(s);
            return s;
        }
    }

    /// <summary>Liste lisible de tout ce qui est détecté (diagnostic : moniteurpc --dump fichier).</summary>
    public static string DumpAll()
    {
        var r = new SensorReader();
        Thread.Sleep(1200);   // les débits et la puissance se calculent entre deux lectures
        var s = r.Read();
        var sb = new StringBuilder();
        sb.AppendLine("Moniteur PC pour Linux " + typeof(SensorReader).Assembly.GetName().Version?.ToString(3));
        sb.AppendLine($"Noyau : {SysFs.Text("/proc/sys/kernel/osrelease")}");
        sb.AppendLine();
        sb.AppendLine($"[Processeur] {s.CpuName}");
        sb.AppendLine($"  capteur de température : {r._cpu.TempSource} -> {Fmt(s.CpuTemp, "°C")}");
        sb.AppendLine($"  RAPL : {r._cpu.DescribeRapl()} -> {Fmt(s.CpuPower, "W")}");
        sb.AppendLine($"  utilisation : {Fmt(s.CpuLoad, "%")}, {s.CoreLoads.Length} cœurs logiques, fréquence max {Fmt(s.CpuClockMHz, "MHz")}");
        sb.AppendLine();
        sb.AppendLine($"[Carte graphique] NVIDIA (NVML) : {(r._nvidia.Available ? r._nvidia.Name : "absente")}");
        if (!r._nvidia.Available) sb.AppendLine($"  AMD (amdgpu) : {r._amd.Describe()}");
        if (s.GpuFound)
            sb.AppendLine($"  temp {Fmt(s.GpuTemp, "°C")}, point chaud {Fmt(s.GpuHotSpot, "°C")}, puissance {Fmt(s.GpuPower, "W")}, " +
                          $"utilisation {Fmt(s.GpuLoad, "%")}, fréquence {Fmt(s.GpuClockMHz, "MHz")}, " +
                          $"mémoire {Fmt(s.VramUsedMB, "Mo")} / {Fmt(s.VramTotalMB, "Mo")}, ventilateur {Fmt(s.GpuFanRpm, "tr/min")} {Fmt(s.GpuFanPct, "%")}");
        sb.AppendLine();
        sb.AppendLine($"[Mémoire] {s.RamUsedGB:0.0} / {s.RamTotalGB:0.0} Go, échange " +
                      (s.SwapTotalGB is double st ? $"{s.SwapUsedGB:0.0} / {st:0.0} Go" : "aucune"));
        foreach (var d in s.Disks) sb.AppendLine($"[Disque] {d.Name} : {d.UsedGB:0.0} / {d.TotalGB:0.0} Go");
        sb.AppendLine($"[Disques] lecture {s.DiskReadMBs:0.00} Mo/s, écriture {s.DiskWriteMBs:0.00} Mo/s");
        sb.AppendLine($"[Réseau] réception {s.NetDownMBs:0.000} Mo/s, envoi {s.NetUpMBs:0.000} Mo/s");
        foreach (var f in s.Fans) sb.AppendLine($"[Ventilateur] {f.Name} : {f.Rpm:0} tr/min");
        sb.AppendLine();
        sb.AppendLine("[hwmon]");
        foreach (var (dir, name) in SysFs.Hwmons())
        {
            sb.AppendLine($"  {Path.GetFileName(dir)} : {name}");
            foreach (var f in SysFs.Files(dir, "*_input"))
                sb.AppendLine($"    {Path.GetFileName(f),-16} {SysFs.Text(f.Replace("_input", "_label")),-16} {SysFs.Text(f)}");
        }
        return sb.ToString();
    }

    private static string Fmt(float? v, string unit) => v is float f ? $"{f:0.#} {unit}" : "—";
}
