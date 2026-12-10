using System.Diagnostics;
using System.Globalization;

namespace MoniteurPC.Sensors;

/// <summary>Mémoire (/proc/meminfo), disques (/proc/mounts, /proc/diskstats), réseau (/proc/net/dev) et ventilateurs (hwmon).</summary>
internal sealed class SystemReader
{
    private static readonly HashSet<string> RealFs = new(StringComparer.Ordinal)
    {
        "ext2", "ext3", "ext4", "btrfs", "xfs", "f2fs", "vfat", "exfat", "ntfs", "ntfs3", "fuseblk",
        "zfs", "bcachefs", "jfs", "reiserfs",
    };
    private static readonly string[] VirtualNics =
        ["lo", "docker", "veth", "br-", "virbr", "vnet", "tun", "tap", "wg", "tailscale", "zt", "lxc", "podman", "cni", "flannel"];
    private static readonly string[] VirtualDisks = ["loop", "ram", "zram", "dm-", "md", "sr", "fd", "nbd"];

    private (ulong Read, ulong Write, long Ticks)? _prevDisk;
    private (ulong Rx, ulong Tx, long Ticks)? _prevNet;

    public SystemReader()
    {
        ReadDiskRates(new Snapshot());
        ReadNetRates(new Snapshot());
    }

    public void Read(Snapshot s)
    {
        ReadMemory(s);
        ReadDiskSpace(s);
        ReadDiskRates(s);
        ReadNetRates(s);
        ReadFans(s);
    }

    private static void ReadMemory(Snapshot s)
    {
        var m = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var l in SysFs.Lines("/proc/meminfo"))
        {
            var parts = l.Split(':', 2);
            if (parts.Length == 2 && double.TryParse(parts[1].Replace("kB", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var kb))
                m[parts[0]] = kb / 1048576.0;   // en Go
        }
        if (m.TryGetValue("MemTotal", out var total) && m.TryGetValue("MemAvailable", out var avail))
        {
            s.RamTotalGB = total;
            s.RamAvailGB = avail;
            s.RamUsedGB = total - avail;
        }
        if (m.TryGetValue("SwapTotal", out var st) && m.TryGetValue("SwapFree", out var sf) && st > 0)
        {
            s.SwapTotalGB = st;
            s.SwapUsedGB = st - sf;
        }
    }

    private static void ReadDiskSpace(Snapshot s)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (dev, mount) in Mounts().OrderBy(m => m.Mount.Length))
        {
            if (!seen.Add(dev)) continue;   // btrfs : un même disque monté plusieurs fois (/, /home…)
            try
            {
                var d = new DriveInfo(mount);
                if (d.TotalSize <= 0) continue;
                s.Disks.Add(new DiskReading(FriendlyMount(mount), (d.TotalSize - d.AvailableFreeSpace) / 1e9, d.TotalSize / 1e9));
            }
            catch { /* point de montage inaccessible */ }
            if (s.Disks.Count >= 4) break;
        }
    }

    public static IEnumerable<(string Dev, string Mount)> Mounts()
    {
        foreach (var l in SysFs.Lines("/proc/mounts"))
        {
            var f = l.Split(' ');
            if (f.Length < 3 || !RealFs.Contains(f[2])) continue;
            if (!f[0].StartsWith("/dev/", StringComparison.Ordinal) && f[2] != "zfs") continue;
            var mount = f[1].Replace("\\040", " ");
            if (mount.StartsWith("/boot", StringComparison.Ordinal) || mount.StartsWith("/snap", StringComparison.Ordinal)) continue;
            yield return (f[0], mount);
        }
    }

    /// <summary>Nom affiché : jamais le nom d'utilisateur contenu dans /media/&lt;utilisateur&gt;/…</summary>
    private static string FriendlyMount(string mount) => mount switch
    {
        "/" => "Système",
        "/home" => "Dossiers personnels",
        _ when mount.StartsWith("/media/", StringComparison.Ordinal) || mount.StartsWith("/run/media/", StringComparison.Ordinal)
            => Path.GetFileName(mount),
        _ => mount,
    };

    private void ReadDiskRates(Snapshot s)
    {
        ulong read = 0, write = 0;
        foreach (var l in SysFs.Lines("/proc/diskstats"))
        {
            var f = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 10) continue;
            var name = f[2];
            if (VirtualDisks.Any(v => name.StartsWith(v, StringComparison.Ordinal))) continue;
            if (!Directory.Exists("/sys/block/" + name)) continue;           // partitions : déjà comptées dans leur disque
            read += ulong.TryParse(f[5], out var r) ? r : 0;                   // secteurs de 512 octets
            write += ulong.TryParse(f[9], out var w) ? w : 0;
        }
        var now = Stopwatch.GetTimestamp();
        if (_prevDisk is { } p && read >= p.Read && write >= p.Write)
        {
            var sec = (now - p.Ticks) / (double)Stopwatch.Frequency;
            if (sec > 0.05)
            {
                s.DiskReadMBs = (read - p.Read) * 512 / 1e6 / sec;
                s.DiskWriteMBs = (write - p.Write) * 512 / 1e6 / sec;
            }
        }
        _prevDisk = (read, write, now);
    }

    private void ReadNetRates(Snapshot s)
    {
        ulong rx = 0, tx = 0;
        foreach (var l in SysFs.Lines("/proc/net/dev").Skip(2))
        {
            var parts = l.Split(':', 2);
            if (parts.Length < 2) continue;
            var nic = parts[0].Trim();
            if (VirtualNics.Any(v => nic.StartsWith(v, StringComparison.Ordinal))) continue;
            var f = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 9) continue;
            rx += ulong.TryParse(f[0], out var r) ? r : 0;
            tx += ulong.TryParse(f[8], out var t) ? t : 0;
        }
        var now = Stopwatch.GetTimestamp();
        if (_prevNet is { } p && rx >= p.Rx && tx >= p.Tx)
        {
            var sec = (now - p.Ticks) / (double)Stopwatch.Frequency;
            if (sec > 0.05)
            {
                s.NetDownMBs = (rx - p.Rx) / 1e6 / sec;
                s.NetUpMBs = (tx - p.Tx) / 1e6 / sec;
            }
        }
        _prevNet = (rx, tx, now);
    }

    private static void ReadFans(Snapshot s)
    {
        foreach (var (dir, name) in SysFs.Hwmons())
        {
            if (name is "amdgpu" or "nouveau" or "nvidia") continue;   // ventilateur de la carte graphique : affiché à part
            foreach (var input in SysFs.Files(dir, "fan*_input"))
            {
                if (SysFs.Long(input) is not long rpm || rpm <= 100) continue;
                var label = SysFs.Text(input.Replace("_input", "_label"));
                var n = Path.GetFileName(input).Replace("fan", "").Replace("_input", "");
                s.Fans.Add(new FanReading(string.IsNullOrWhiteSpace(label) ? $"Ventilateur {n}" : FrenchFanName(label), rpm));
            }
        }
    }

    private static string FrenchFanName(string name) =>
        name.Replace("Fan", "Ventilateur").Replace("fan", "ventilateur").Replace("CPU", "processeur").Replace("System", "boîtier");
}
