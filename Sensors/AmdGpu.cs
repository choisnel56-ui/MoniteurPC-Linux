namespace MoniteurPC.Sensors;

/// <summary>Carte AMD (pilote amdgpu) lue dans /sys/class/drm/cardN/device et son dossier hwmon.</summary>
internal sealed class AmdGpu
{
    private readonly string? _dev;
    private readonly string? _hwmon;

    public bool Available => _dev != null;
    public string Name { get; } = "AMD Radeon";

    public AmdGpu()
    {
        // Plusieurs cartes AMD (une intégrée + une dédiée) : on garde celle qui a le plus de mémoire vidéo.
        var cards = SysFs.Dirs("/sys/class/drm", "card*")
            .Where(c => !Path.GetFileName(c).Contains('-'))
            .Select(c => Path.Combine(c, "device"))
            .Where(d => SysFs.Text(Path.Combine(d, "vendor")) == "0x1002" && File.Exists(Path.Combine(d, "gpu_busy_percent")))
            .OrderByDescending(d => SysFs.Long(Path.Combine(d, "mem_info_vram_total")) ?? 0)
            .ToList();
        _dev = cards.FirstOrDefault();
        if (_dev == null) return;
        _hwmon = SysFs.Dirs(Path.Combine(_dev, "hwmon"), "hwmon*").FirstOrDefault();
        var product = SysFs.Text(Path.Combine(_dev, "product_name"));
        if (!string.IsNullOrWhiteSpace(product)) Name = product.Replace("AMD ", "");
    }

    public void Read(Snapshot s)
    {
        if (_dev == null) return;
        s.GpuFound = true;
        s.GpuName = Name;
        if (SysFs.Long(Path.Combine(_dev, "gpu_busy_percent")) is long busy) s.GpuLoad = busy;
        if (SysFs.Long(Path.Combine(_dev, "mem_info_vram_used")) is long used) s.VramUsedMB = used / 1048576f;
        if (SysFs.Long(Path.Combine(_dev, "mem_info_vram_total")) is long total) s.VramTotalMB = total / 1048576f;
        if (_hwmon == null) return;

        foreach (var input in SysFs.Files(_hwmon, "temp*_input"))
        {
            var label = SysFs.Text(input.Replace("_input", "_label")) ?? "edge";
            if (SysFs.Long(input) is not long milli) continue;
            if (label == "edge") s.GpuTemp = milli / 1000f;
            else if (label == "junction") s.GpuHotSpot = milli / 1000f;
        }
        // Puissance en microwatts : power1_average (anciens noyaux) ou power1_input (RDNA3 et suivants).
        var uw = SysFs.Long(Path.Combine(_hwmon, "power1_average")) ?? SysFs.Long(Path.Combine(_hwmon, "power1_input"));
        if (uw is long p) s.GpuPower = p / 1e6f;
        if (SysFs.Long(Path.Combine(_hwmon, "freq1_input")) is long hz) s.GpuClockMHz = hz / 1e6f;
        if (SysFs.Long(Path.Combine(_hwmon, "fan1_input")) is long rpm) s.GpuFanRpm = rpm;
        if (SysFs.Long(Path.Combine(_hwmon, "pwm1")) is long pwm) s.GpuFanPct = pwm * 100f / 255f;
    }

    public string Describe() => _dev == null ? "aucune" : $"{Name} ({_dev}, hwmon : {_hwmon ?? "aucun"})";
}
