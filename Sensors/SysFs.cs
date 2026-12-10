using System.Globalization;

namespace MoniteurPC.Sensors;

/// <summary>Petites aides pour lire les fichiers de /sys et /proc sans jamais planter.</summary>
internal static class SysFs
{
    public static string? Text(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch { return null; }
    }

    public static long? Long(string path) =>
        long.TryParse(Text(path), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Lit un entier ; distingue « fichier absent » de « lecture refusée ».</summary>
    public static long? Long(string path, out bool denied)
    {
        denied = false;
        try
        {
            if (!File.Exists(path)) return null;
            return long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
        catch (UnauthorizedAccessException) { denied = true; return null; }
        catch (IOException ex) when (ex.HResult == 13 || ex.Message.Contains("denied", StringComparison.OrdinalIgnoreCase))
        { denied = true; return null; }
        catch { return null; }
    }

    public static string[] Dirs(string path, string pattern = "*")
    {
        try { return Directory.Exists(path) ? Directory.GetDirectories(path, pattern).OrderBy(d => d, StringComparer.Ordinal).ToArray() : []; }
        catch { return []; }
    }

    public static string[] Files(string path, string pattern)
    {
        try { return Directory.Exists(path) ? Directory.GetFiles(path, pattern).OrderBy(d => d, StringComparer.Ordinal).ToArray() : []; }
        catch { return []; }
    }

    public static string[] Lines(string path)
    {
        try { return File.Exists(path) ? File.ReadAllLines(path) : []; }
        catch { return []; }
    }

    /// <summary>Tous les capteurs hwmon : (dossier, nom du pilote).</summary>
    public static IEnumerable<(string Dir, string Name)> Hwmons() =>
        Dirs("/sys/class/hwmon", "hwmon*").Select(d => (d, Text(Path.Combine(d, "name")) ?? ""));
}
