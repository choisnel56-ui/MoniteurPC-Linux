using System.Diagnostics;
using System.Globalization;

namespace MoniteurPC.Sensors;

/// <summary>Processeur : utilisation par cœur (/proc/stat), fréquence, température (hwmon) et puissance (RAPL).</summary>
internal sealed class CpuReader
{
    private (ulong Busy, ulong Total)[] _prev = [];
    private readonly string? _tempFile;
    private readonly List<RaplZone> _rapl = new();
    public string Name { get; }
    public string TempSource { get; }

    public CpuReader()
    {
        Name = ShortName(SysFs.Lines("/proc/cpuinfo")
            .FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal))?.Split(':', 2)[1].Trim() ?? "Processeur");
        (_tempFile, TempSource) = FindTempSensor();

        // Zones RAPL de premier niveau (une par processeur physique) : intel-rapl:0, intel-rapl:1…
        // Sur les processeurs AMD récents, le noyau les expose aussi sous ce nom.
        foreach (var dir in SysFs.Dirs("/sys/class/powercap", "intel-rapl:*"))
        {
            var id = Path.GetFileName(dir);
            if (id.Count(c => c == ':') != 1) continue;                          // ignore les sous-zones (core, uncore, dram)
            if (!(SysFs.Text(Path.Combine(dir, "name")) ?? "").StartsWith("package", StringComparison.Ordinal)) continue;
            _rapl.Add(new RaplZone(dir));
        }
        ReadLoads();   // première mesure de référence
    }

    public void Read(Snapshot s)
    {
        s.CpuName = Name;
        var loads = ReadLoads();
        if (loads.Length > 0)
        {
            s.CpuLoad = loads[0];
            s.CoreLoads = loads[1..];
        }
        s.CpuClockMHz = MaxClockMHz();
        if (_tempFile != null && SysFs.Long(_tempFile) is long milli) s.CpuTemp = milli / 1000f;

        if (_rapl.Count > 0)
        {
            float total = 0; bool any = false;
            foreach (var z in _rapl)
            {
                var w = z.ReadWatts(out var denied);
                if (denied) s.CpuPowerDenied = true;
                if (w is float v) { total += v; any = true; }
            }
            if (any) s.CpuPower = total;
        }
    }

    /// <summary>Index 0 = total, puis un élément par cœur logique (en %).</summary>
    private float[] ReadLoads()
    {
        var lines = SysFs.Lines("/proc/stat").Where(l => l.StartsWith("cpu", StringComparison.Ordinal)).ToArray();
        var now = new (ulong Busy, ulong Total)[lines.Length];
        var result = new float[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            var f = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                .Select(x => ulong.TryParse(x, out var v) ? v : 0UL).ToArray();
            if (f.Length < 4) continue;
            // user nice system idle iowait irq softirq steal (guest et guest_nice sont déjà inclus dans user)
            ulong idle = f[3] + (f.Length > 4 ? f[4] : 0);
            ulong total = f.Take(Math.Min(8, f.Length)).Aggregate(0UL, (a, b) => a + b);
            now[i] = (total - idle, total);
            if (i < _prev.Length && total > _prev[i].Total)
                result[i] = Math.Clamp(100f * (now[i].Busy - _prev[i].Busy) / (total - _prev[i].Total), 0, 100);
        }
        _prev = now;
        return result;
    }

    private static float? MaxClockMHz()
    {
        long max = 0;
        foreach (var cpu in SysFs.Dirs("/sys/devices/system/cpu", "cpu*"))
            if (SysFs.Long(Path.Combine(cpu, "cpufreq", "scaling_cur_freq")) is long khz && khz > max) max = khz;
        if (max > 0) return max / 1000f;

        // Sans pilote cpufreq (machine virtuelle, par exemple) : valeur indiquée par /proc/cpuinfo.
        float mhz = 0;
        foreach (var l in SysFs.Lines("/proc/cpuinfo").Where(l => l.StartsWith("cpu MHz", StringComparison.Ordinal)))
            if (float.TryParse(l.Split(':', 2)[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > mhz) mhz = v;
        return mhz > 0 ? mhz : null;
    }

    /// <summary>Cherche le capteur de température du processeur, du plus fiable au moins fiable.</summary>
    private static (string? File, string Source) FindTempSensor()
    {
        var hw = SysFs.Hwmons().ToList();
        // AMD : k10temp (Tctl / Tdie) ou zenpower ; Intel : coretemp (« Package id 0 »).
        foreach (var name in new[] { "k10temp", "zenpower", "coretemp", "cpu_thermal", "soc_thermal" })
        {
            foreach (var (dir, n) in hw.Where(h => h.Name == name))
            {
                var inputs = SysFs.Files(dir, "temp*_input");
                string? Labelled(params string[] labels) => inputs.FirstOrDefault(f =>
                    labels.Any(l => (SysFs.Text(f.Replace("_input", "_label")) ?? "").StartsWith(l, StringComparison.OrdinalIgnoreCase)));
                var file = Labelled("Tdie", "Tctl", "Package id") ?? inputs.FirstOrDefault();
                if (file != null && SysFs.Long(file) != null) return (file, n);
            }
        }
        // Repli : zone thermique « x86_pkg_temp » (Intel).
        foreach (var zone in SysFs.Dirs("/sys/class/thermal", "thermal_zone*"))
            if (SysFs.Text(Path.Combine(zone, "type")) == "x86_pkg_temp")
                return (Path.Combine(zone, "temp"), "x86_pkg_temp");
        return (null, "aucun");
    }

    public string DescribeRapl()
    {
        if (_rapl.Count == 0) return "aucune zone RAPL (/sys/class/powercap/intel-rapl:*)";
        return string.Join(", ", _rapl.Select(z =>
        {
            z.ReadWatts(out var denied);
            return $"{Path.GetFileName(z.Dir)} ({(denied ? "lecture refusée" : "lisible")})";
        }));
    }

    private static string ShortName(string name) =>
        name.Replace("(R)", "").Replace("(TM)", "").Replace("13th Gen ", "").Replace("12th Gen ", "").Replace("14th Gen ", "")
            .Replace("Intel Core ", "").Replace("Intel ", "").Replace("AMD ", "").Replace(" CPU", "")
            .Replace("  ", " ").Trim();

    /// <summary>Compteur d'énergie RAPL (en microjoules) converti en watts moyens depuis la lecture précédente.</summary>
    private sealed class RaplZone(string dir)
    {
        public string Dir { get; } = dir;
        private readonly long _max = SysFs.Long(Path.Combine(dir, "max_energy_range_uj")) ?? long.MaxValue;
        private long _lastUj = -1;
        private long _lastTicks;

        public float? ReadWatts(out bool denied)
        {
            var uj = SysFs.Long(Path.Combine(Dir, "energy_uj"), out denied);
            if (uj is not long e) return null;
            var now = Stopwatch.GetTimestamp();
            float? w = null;
            if (_lastUj >= 0)
            {
                var delta = e >= _lastUj ? e - _lastUj : e + (_max - _lastUj);   // le compteur repart à zéro
                var sec = (now - _lastTicks) / (double)Stopwatch.Frequency;
                if (sec > 0.05) w = (float)(delta / 1e6 / sec);
            }
            _lastUj = e;
            _lastTicks = now;
            return w;
        }
    }
}
