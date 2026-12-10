namespace MoniteurPC.Sensors;

public sealed record FanReading(string Name, float Rpm);

public sealed record DiskReading(string Name, double UsedGB, double TotalGB);

/// <summary>Une mesure complète, prise toutes les secondes.</summary>
public sealed class Snapshot
{
    public string CpuName = "Processeur";
    public float? CpuTemp, CpuPower, CpuLoad, CpuClockMHz;
    public float[] CoreLoads = [];
    /// <summary>La puissance RAPL existe mais le système en refuse la lecture (réservée à root).</summary>
    public bool CpuPowerDenied;

    public bool GpuFound;
    public string GpuName = "Carte graphique";
    public float? GpuTemp, GpuHotSpot, GpuPower, GpuLoad, GpuClockMHz, GpuFanRpm, GpuFanPct, VramUsedMB, VramTotalMB;

    public double? RamUsedGB, RamTotalGB, RamAvailGB, SwapUsedGB, SwapTotalGB;

    public List<DiskReading> Disks = new();
    public double? DiskReadMBs, DiskWriteMBs;
    public double? NetDownMBs, NetUpMBs;

    public List<FanReading> Fans = new();
}
