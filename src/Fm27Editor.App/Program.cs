using Avalonia;

namespace Fm27Editor.App;

internal static class Program
{
    /// <summary>True when started as Fm27Scout.exe or with --scout: the app opens the read-only scout window instead of the editor.</summary>
    internal static bool ScoutMode { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        ScoutMode = args.Contains("--scout", StringComparer.OrdinalIgnoreCase) ||
            Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "").Contains("Scout", StringComparison.OrdinalIgnoreCase);
        // The app always runs as the normal user; the privileged helper is installed on first connect by
        // MacElevation.EnsureHelperInstalled (see Backend.ConnectAsync).
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
