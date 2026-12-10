using System.Runtime.InteropServices;
using System.Text;

namespace MoniteurPC.Sensors;

/// <summary>
/// Carte NVIDIA lue directement dans le pilote (libnvidia-ml.so.1, la même interface NVML que nvml.dll sous Windows).
/// Sur certains pilotes, la lecture « instantanée » de la puissance est refusée mais les échantillons
/// restent disponibles : on fait alors la moyenne des échantillons récents.
/// </summary>
internal sealed class NvidiaGpu
{
    private const string Lib = "libnvidia-ml.so.1";
    private const int TotalPowerSamples = 0;   // NVML_TOTAL_POWER_SAMPLES
    private const int TempGpu = 0;             // NVML_TEMPERATURE_GPU
    private const int ClockGraphics = 0;       // NVML_CLOCK_GRAPHICS
    private readonly IntPtr _device;
    private ulong _lastSeen;
    private float? _lastPower;

    public bool Available { get; }
    public string Name { get; } = "NVIDIA";

    public NvidiaGpu()
    {
        try
        {
            Available = nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out _device) == 0;
            if (Available)
            {
                var buf = new byte[96];
                if (nvmlDeviceGetName(_device, buf, (uint)buf.Length) == 0)
                    Name = Encoding.ASCII.GetString(buf).TrimEnd('\0').Replace("NVIDIA ", "").Replace("GeForce ", "").Trim();
            }
        }
        catch { Available = false; }   // pas de carte NVIDIA, ou pilote propriétaire absent
    }

    public void Read(Snapshot s)
    {
        if (!Available) return;
        s.GpuFound = true;
        s.GpuName = Name;
        try
        {
            if (nvmlDeviceGetTemperature(_device, TempGpu, out uint t) == 0) s.GpuTemp = t;
            if (nvmlDeviceGetUtilizationRates(_device, out var u) == 0) s.GpuLoad = u.Gpu;
            if (nvmlDeviceGetClockInfo(_device, ClockGraphics, out uint mhz) == 0) s.GpuClockMHz = mhz;
            if (nvmlDeviceGetMemoryInfo(_device, out var m) == 0)
            {
                s.VramUsedMB = m.Used / 1048576f;
                s.VramTotalMB = m.Total / 1048576f;
            }
            if (nvmlDeviceGetFanSpeed(_device, out uint pct) == 0) s.GpuFanPct = pct;
            s.GpuPower = ReadWatts();
        }
        catch { /* une fonction absente d'un vieux pilote ne doit pas tout bloquer */ }
    }

    private float? ReadWatts()
    {
        if (nvmlDeviceGetPowerUsage(_device, out uint mw) == 0) return _lastPower = mw / 1000f;

        uint count = 0;
        if (nvmlDeviceGetSamples(_device, TotalPowerSamples, _lastSeen, out _, ref count, null) != 0 || count == 0)
            return _lastPower;
        var samples = new Sample[count];
        if (nvmlDeviceGetSamples(_device, TotalPowerSamples, _lastSeen, out _, ref count, samples) != 0 || count == 0)
            return _lastPower;

        double sum = 0;
        for (int i = 0; i < count; i++)
        {
            sum += (uint)samples[i].Value;   // milliwatts
            _lastSeen = Math.Max(_lastSeen, samples[i].TimeStamp);
        }
        return _lastPower = (float)(sum / count / 1000);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Sample { public ulong TimeStamp; public ulong Value; }
    [StructLayout(LayoutKind.Sequential)] private struct Utilization { public uint Gpu; public uint Memory; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory { public ulong Total; public ulong Free; public ulong Used; }

    [DllImport(Lib)] private static extern int nvmlInit_v2();
    [DllImport(Lib)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Lib)] private static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);
    [DllImport(Lib)] private static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint celsius);
    [DllImport(Lib)] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization rates);
    [DllImport(Lib)] private static extern int nvmlDeviceGetClockInfo(IntPtr device, int type, out uint mhz);
    [DllImport(Lib)] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory memory);
    [DllImport(Lib)] private static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint percent);
    [DllImport(Lib)] private static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    [DllImport(Lib)]
    private static extern int nvmlDeviceGetSamples(IntPtr device, int type, ulong lastSeenTimeStamp,
        out int sampleValType, ref uint sampleCount, [Out] Sample[]? samples);
}
