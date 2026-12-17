using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using MoniteurPC.Sensors;

namespace MoniteurPC;

public partial class MainWindow : Window
{
    private static readonly string ConfigDir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoniteurPC");
    private static readonly string SettingsPath = System.IO.Path.Combine(ConfigDir, "settings.json");
    private static readonly string AutostartPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "moniteurpc.desktop");

    // Palette Ardoise : rouge = normal, ambre = chaud, blanc = trop chaud.
    private static readonly Color Normal = Color.FromRgb(0xE3, 0x24, 0x2B);
    private static readonly Color Hot = Color.FromRgb(0xFF, 0xB3, 0x47);
    private static readonly Color TooHot = Color.FromRgb(0xFF, 0xFF, 0xFF);
    private static readonly IBrush NormalBrush = new ImmutableSolidColorBrush(Normal);
    private static readonly IBrush HotBrush = new ImmutableSolidColorBrush(Hot);
    private static readonly IBrush TooHotBrush = new ImmutableSolidColorBrush(TooHot);
    private static readonly IBrush TextBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xF3, 0xED, 0xED));
    private static readonly IBrush MutedBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x9A, 0x8E, 0x90));
    private static readonly IBrush TrackBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x2A, 0x1A, 0x1D));

    private SensorReader? _reader;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _saveLater = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private bool _busy;
    private Settings _settings = new();
    private readonly List<Rectangle> _coreBars = new();

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
        if (Program.CapturePath != null)
        {
            // Capture d'écran : la fenêtre est agrandie deux fois pour une image nette.
            Zoom.LayoutTransform = new ScaleTransform(CaptureScale, CaptureScale);
            Width *= CaptureScale;
        }

        Root.PointerPressed += OnDrag;
        Root.PointerMoved += OnResizeMove;
        Root.PointerReleased += OnResizeEnd;
        _saveLater.Tick += (_, _) => { _saveLater.Stop(); SaveSettings(); };
        PositionChanged += (_, _) => { _saveLater.Stop(); _saveLater.Start(); };

        Opened += async (_, _) =>
        {
            try { _reader = await Task.Run(() => new SensorReader()); }
            catch (Exception ex) { ShowStatus("Capteurs indisponibles : " + ex.Message); return; }
            _timer.Tick += async (_, _) => await Refresh();
            _timer.Start();
            await Refresh();
            if (Program.CapturePath is { } png) _ = CaptureAndQuit(png);
        };
        Closing += (_, _) =>
        {
            SaveSettings();
            _timer.Stop();
        };
    }

    // ---------- Mise à jour des mesures ----------

    private async Task Refresh()
    {
        if (_busy || _reader == null) return;
        _busy = true;
        try
        {
            var s = await Task.Run(_reader.Read);
            Render(s);
            LiveDot.Fill = NormalBrush;
        }
        catch (Exception ex)
        {
            LiveDot.Fill = TooHotBrush;
            ShowStatus("Erreur de lecture : " + ex.Message);
        }
        finally { _busy = false; }
    }

    private void Render(Snapshot s)
    {
        // Processeur
        CpuName.Text = s.CpuName;
        ToolTip.SetTip(CpuName, s.CpuName);
        SetTemp(CpuTemp, CpuBar, s.CpuTemp, warn: 75, hot: 90);
        CpuPower.Text = s.CpuPowerDenied && s.CpuPower is null ? "accès refusé" : Watts(s.CpuPower);
        CpuLoad.Text = Pct(s.CpuLoad);
        CpuClock.Text = s.CpuClockMHz is float c ? $"{c / 1000:0.00} GHz" : "—";
        RenderCores(s.CoreLoads);

        // Carte graphique
        GpuDetails.IsVisible = s.GpuFound;
        if (s.GpuFound)
        {
            GpuName.Text = s.GpuName;
            SetTemp(GpuTemp, GpuBar, s.GpuTemp, warn: 72, hot: 85);
            GpuPower.Text = s.GpuPower is null ? "non fournie" : Watts(s.GpuPower);
            GpuLoad.Text = Pct(s.GpuLoad);
            GpuHot.Text = s.GpuHotSpot is float h ? $"{h:0} °C" : "—";
            GpuClock.Text = s.GpuClockMHz is float g ? $"{g:0} MHz" : "—";
            GpuVram.Text = s.VramUsedMB is float u
                ? (s.VramTotalMB is float t ? $"{u / 1024:0.0} / {t / 1024:0} Go" : $"{u / 1024:0.0} Go")
                : "—";
            GpuFan.Text = s.GpuFanRpm is float rpm
                ? (s.GpuFanPct is float p ? $"{rpm:0} tr/min · {p:0} %" : $"{rpm:0} tr/min")
                : (s.GpuFanPct is float p2 ? $"{p2:0} %" : "—");
        }
        else
        {
            GpuName.Text = "Aucune carte NVIDIA ou AMD détectée";
            GpuTemp.Text = "—";
            GpuTemp.Foreground = TextBrush;
            GpuTemp.Effect = null;
        }

        // Mémoire vive
        if (s.RamUsedGB is double used && s.RamTotalGB is double total && total > 0)
        {
            RamText.Text = $"{used:0.0} / {total:0} Go";
            RamFree.Text = s.RamAvailGB is double a ? $"{a:0.0} Go" : "—";
            SetBar(RamBar, (float)(used / total));
        }
        SwapText.Text = s.SwapTotalGB is double st ? $"{s.SwapUsedGB:0.0} / {st:0.#} Go" : "aucune";

        // Disques
        RenderRows(DisksPanel, s.Disks.Select(d => (d.Name, $"{d.UsedGB:0} / {d.TotalGB:0} Go", (float?)(d.UsedGB / d.TotalGB))).ToList());
        DiskIo.Text = s.DiskReadMBs is double r && s.DiskWriteMBs is double w ? $"{Rate(r)} · {Rate(w)}" : "—";

        // Réseau
        NetDown.Text = s.NetDownMBs is double down ? Rate(down) : "—";
        NetUp.Text = s.NetUpMBs is double up ? Rate(up) : "—";

        // Ventilateurs
        FansSection.IsVisible = s.Fans.Count > 0;
        RenderRows(FansPanel, s.Fans.Select(f => (f.Name, $"{f.Rpm:0} tr/min", (float?)null)).ToList());

        (TotalLabel.Text, TotalPower.Text) = (s.CpuPower, s.GpuPower) switch
        {
            (float a, float b) => ("Consommation CPU + GPU", $"{a + b:0} W"),
            (float a, null) => ("Consommation processeur", $"{a:0} W"),
            (null, float b) => ("Consommation carte graphique", $"{b:0} W"),
            _ => ("Consommation", "—"),
        };

        var msgs = new List<string>();
        if (s.CpuPowerDenied && s.CpuPower is null)
            msgs.Add("Puissance du processeur : le système réserve sa lecture (RAPL) à l'administrateur. " +
                     "Pour l'autoriser pour votre compte seulement : pkexec /usr/share/moniteurpc/autoriser-rapl.sh");
        if (s.CpuTemp is null)
            msgs.Add("Température du processeur introuvable (aucun capteur k10temp ou coretemp : normal dans une machine virtuelle).");
        if (msgs.Count > 0) ShowStatus(string.Join("\n", msgs));
        else Status.IsVisible = false;
    }

    private void RenderCores(float[] loads)
    {
        if (_coreBars.Count != loads.Length)
        {
            CoresGrid.Children.Clear();
            CoresGrid.ColumnDefinitions.Clear();
            _coreBars.Clear();
            for (int i = 0; i < loads.Length; i++)
            {
                CoresGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                var track = new Border { Background = TrackBrush, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(1, 0) };
                var bar = new Rectangle
                {
                    Fill = NormalBrush, RadiusX = 1.5, RadiusY = 1.5, VerticalAlignment = VerticalAlignment.Bottom,
                    Height = 22, RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                    RenderTransform = new ScaleTransform(1, 0),
                };
                track.Child = bar;
                Grid.SetColumn(track, i);
                CoresGrid.Children.Add(track);
                _coreBars.Add(bar);
            }
            CoresGrid.IsVisible = loads.Length > 0;
        }
        for (int i = 0; i < loads.Length; i++)
        {
            if (_coreBars[i].RenderTransform is ScaleTransform st) st.ScaleY = Math.Clamp(loads[i] / 100f, 0.04, 1);
            _coreBars[i].Fill = loads[i] >= 90 ? HotBrush : NormalBrush;
            ToolTip.SetTip((Control)_coreBars[i].Parent!, $"Cœur {i} : {loads[i]:0} %");
        }
    }

    /// <summary>Lignes « nom · valeur » (avec une barre facultative), recréées seulement si leur nombre change.</summary>
    private static void RenderRows(StackPanel panel, List<(string Name, string Value, float? Ratio)> rows)
    {
        if (panel.Children.Count != rows.Count)
        {
            panel.Children.Clear();
            foreach (var row in rows)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                g.Children.Add(new TextBlock { Classes = { "label" }, TextTrimming = TextTrimming.CharacterEllipsis });
                var val = new TextBlock { Classes = { "val" } };
                Grid.SetColumn(val, 1);
                g.Children.Add(val);
                var sp = new StackPanel();
                sp.Children.Add(g);
                if (row.Ratio != null)
                {
                    var barGrid = new Grid { Margin = new Thickness(0, 1, 0, 5) };
                    barGrid.Children.Add(new Rectangle { Classes = { "bar" }, Fill = TrackBrush, Height = 3 });
                    barGrid.Children.Add(new Rectangle
                    {
                        Classes = { "bar" }, Fill = NormalBrush, Height = 3,
                        RenderTransform = new ScaleTransform(0, 1),
                    });
                    sp.Children.Add(barGrid);
                }
                panel.Children.Add(sp);
            }
        }
        for (int i = 0; i < rows.Count; i++)
        {
            var sp = (StackPanel)panel.Children[i];
            var g = (Grid)sp.Children[0];
            ((TextBlock)g.Children[0]).Text = rows[i].Name;
            ((TextBlock)g.Children[1]).Text = rows[i].Value;
            if (rows[i].Ratio is float ratio && sp.Children.Count > 1)
            {
                var bar = (Rectangle)((Grid)sp.Children[1]).Children[1];
                SetBar(bar, ratio);
                bar.Fill = ratio >= 0.9f ? HotBrush : NormalBrush;
            }
        }
    }

    private static void SetTemp(TextBlock text, Rectangle bar, float? value, float warn, float hot)
    {
        if (value is not float v) { text.Text = "—"; text.Foreground = TextBrush; text.Effect = null; SetBar(bar, 0); return; }
        var (brush, color) = v >= hot ? (TooHotBrush, TooHot) : v >= warn ? (HotBrush, Hot) : (NormalBrush, Normal);
        text.Text = $"{v:0}°";
        if (!ReferenceEquals(text.Foreground, brush))
        {
            text.Foreground = brush;
            text.Effect = Glow(color);
            bar.Fill = brush;
            bar.Effect = Glow(color);
        }
        SetBar(bar, v / 100f);
    }

    private static DropShadowEffect Glow(Color c) =>
        new() { Color = c, BlurRadius = 14, OffsetX = 0, OffsetY = 0, Opacity = 0.85 };

    private static void SetBar(Rectangle bar, float ratio)
    {
        if (bar.RenderTransform is ScaleTransform st) st.ScaleX = Math.Clamp(ratio, 0, 1);
    }

    private static string Watts(float? w) => w is float v ? $"{v:0.0} W" : "—";
    private static string Pct(float? p) => p is float v ? $"{v:0} %" : "—";
    private static string Rate(double mbs) => mbs >= 1 ? $"{mbs:0.0} Mo/s" : $"{mbs * 1000:0} ko/s";

    private void ShowStatus(string msg)
    {
        Status.Text = msg;
        Status.IsVisible = true;
    }

    // ---------- Capture d'écran (moniteurpc --capture fichier.png) ----------

    private const double CaptureScale = 2;

    private async Task CaptureAndQuit(string path)
    {
        await Task.Delay(4000);   // laisse le temps aux débits et à la puissance de se calculer
        var oldBg = Root.Background;
        Root.Background = new ImmutableSolidColorBrush(Color.FromRgb(0x0C, 0x0A, 0x0B));
        await Task.Delay(100);
        // Mesure à pleine hauteur, même si l'écran est plus petit que le widget agrandi.
        var width = Zoom.Bounds.Width;
        Zoom.Measure(new Size(width, double.PositiveInfinity));
        var full = Zoom.DesiredSize;
        Zoom.Arrange(new Rect(0, 0, width, full.Height));
        {
            var size = new PixelSize((int)Math.Ceiling(width), (int)Math.Ceiling(full.Height));
            using var bmp = new RenderTargetBitmap(size, new Vector(96, 96));
            bmp.Render(Zoom);
#pragma warning disable CS0618 // format PNG par défaut, ce qui convient ici
            bmp.Save(path);
#pragma warning restore CS0618
        }
        Root.Background = oldBg;
        Close();
    }

    // ---------- Interactions ----------

    private void OnDrag(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is Button) return;
        if (NearRightEdge(e))
        {
            _resizing = true;
            _resizeStartX = e.GetPosition(this).X;
            _resizeStartW = Width;
            e.Pointer.Capture(Root);
            e.Handled = true;
            return;
        }
        BeginMoveDrag(e);
    }

    private const double MinWidgetWidth = 260, MaxWidgetWidth = 480;

    // ---------- Largeur réglable : tirer le bord droit (le texte garde sa taille) ----------

    private const double ResizeEdge = 8;
    private bool _resizing;
    private double _resizeStartX, _resizeStartW;
    private static readonly Cursor ResizeCursor = new(StandardCursorType.SizeWestEast);

    private bool NearRightEdge(PointerEventArgs e) => e.GetPosition(Root).X >= Root.Bounds.Width - ResizeEdge;

    private void OnResizeMove(object? sender, PointerEventArgs e)
    {
        if (_resizing)
        {
            Width = Math.Clamp(_resizeStartW + e.GetPosition(this).X - _resizeStartX, MinWidgetWidth, MaxWidgetWidth);
            return;
        }
        Root.Cursor = NearRightEdge(e) ? ResizeCursor : null;
    }

    private void OnResizeEnd(object? sender, PointerReleasedEventArgs e)
    {
        if (!_resizing) return;
        _resizing = false;
        e.Pointer.Capture(null);
        _settings.Width = Math.Round(Width);
        SaveSettings();
    }


    private void OnToggleTopmost(object? sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        ApplyTopmostVisual();
        SaveSettings();
    }

    private void ApplyTopmostVisual()
    {
        MenuTopmost.IsChecked = Topmost;
        PinBtn.Opacity = Topmost ? 1 : 0.45;
        ToolTip.SetTip(PinBtn, Topmost ? "Toujours au premier plan (activé)" : "Toujours au premier plan (désactivé)");
    }

    private void OnOpacity(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } &&
            double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var o))
        {
            Opacity = o;
            SaveSettings();
        }
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnQuit(object? sender, RoutedEventArgs e) => Close();

    // ---------- Démarrage automatique (~/.config/autostart) ----------

    private void OnToggleStartup(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (File.Exists(AutostartPath)) File.Delete(AutostartPath);
            else
            {
                // Installé par le paquet : la commande « moniteurpc » est dans le PATH. Sinon, chemin complet.
                var exe = File.Exists("/usr/bin/moniteurpc") ? "moniteurpc" : $"\"{Environment.ProcessPath}\"";
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(AutostartPath)!);
                File.WriteAllText(AutostartPath, $"""
                    [Desktop Entry]
                    Type=Application
                    Name=Moniteur PC
                    Comment=Widget de surveillance du PC
                    Exec={exe}
                    Icon=moniteurpc
                    X-GNOME-Autostart-enabled=true
                    X-GNOME-Autostart-Delay=10

                    """);
            }
        }
        catch (Exception ex) { ShowStatus("Impossible de modifier le démarrage automatique : " + ex.Message); }
        MenuStartup.IsChecked = File.Exists(AutostartPath);
    }

    // ---------- Réglages ----------

    private sealed class Settings
    {
        public int? Left { get; set; }
        public int? Top { get; set; }
        public bool Topmost { get; set; } = true;
        public double Opacity { get; set; } = 1.0;
        public double? Width { get; set; }
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                _settings = JsonSerializer.Deserialize(File.ReadAllText(SettingsPath), SettingsContext.Default.Settings) ?? new();
        }
        catch { _settings = new(); }

        Topmost = _settings.Topmost;
        Opacity = Math.Clamp(_settings.Opacity, 0.3, 1.0);
        if (_settings.Width is double w && w >= MinWidgetWidth && w <= MaxWidgetWidth) Width = w;
        ApplyTopmostVisual();
        MenuStartup.IsChecked = File.Exists(AutostartPath);

        if (_settings.Left is int l && _settings.Top is int t)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(l, t);
        }
        else
        {
            // Par défaut : en haut à droite de l'écran principal.
            Opened += (_, _) =>
            {
                if (Screens.Primary is { } scr)
                {
                    var wa = scr.WorkingArea;
                    Position = new PixelPoint(wa.Right - (int)(Width * scr.Scaling) - 12, wa.Y + 12);
                }
            };
        }
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Left = Position.X;
            _settings.Top = Position.Y;
            _settings.Topmost = Topmost;
            _settings.Opacity = Opacity;
            Directory.CreateDirectory(ConfigDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_settings, SettingsContext.Default.Settings));
        }
        catch { /* réglages non critiques */ }
    }

    [System.Text.Json.Serialization.JsonSerializable(typeof(Settings))]
    private sealed partial class SettingsContext : System.Text.Json.Serialization.JsonSerializerContext;
}
