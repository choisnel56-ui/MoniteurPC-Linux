using System.Text;
using Avalonia;
using MoniteurPC.Sensors;

namespace MoniteurPC;

internal static class Program
{
    /// <summary>Fichier PNG demandé par --capture (le widget s'enregistre en image puis se ferme).</summary>
    public static string? CapturePath;

    [STAThread]
    public static int Main(string[] args)
    {
        // Pas de dépendance à ICU : culture neutre, mais nombres à la française (virgule décimale).
        var fr = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
        fr.NumberFormat.NumberDecimalSeparator = ",";
        fr.NumberFormat.NumberGroupSeparator = "\u202F";
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = fr;
        System.Globalization.CultureInfo.CurrentCulture = fr;

        if (args.Length >= 2 && args[0] == "--dump")
        {
            File.WriteAllText(args[1], SensorReader.DumpAll(), new UTF8Encoding(false));
            return 0;
        }
        if (args.Length >= 1 && args[0] is "--version" or "-v")
        {
            Console.WriteLine("Moniteur PC pour Linux " + typeof(Program).Assembly.GetName().Version?.ToString(3));
            return 0;
        }
        if (args.Length >= 1 && args[0] is "--help" or "-h")
        {
            Console.WriteLine("""
                Moniteur PC pour Linux

                  moniteurpc                    lance le widget
                  moniteurpc --dump <fichier>   écrit la liste des capteurs détectés, puis quitte
                  moniteurpc --capture <png>    enregistre une image du widget après quelques secondes, puis quitte
                  moniteurpc --version          affiche la version
                """);
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--capture") CapturePath = args[1];

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont();
}
