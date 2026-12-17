using Avalonia.Controls;
using Avalonia;
using Qx.Desktop.Composition;
using Qx.Desktop.Services;
using Qx.Presentation.Platform;
using Qx.Presentation.Runtime;
using Qx.Presentation.Services.Logging;

namespace Qx.Desktop;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        ProfileOverrides overrides = ProfileOverrides.FromEnvironment();
        IAppPaths paths = overrides.Paths();
        CrashLog.Install(paths.CrashLogFile);
        using DiagnosticsHub diagnostics = DiagnosticsHub.Start(paths);
        CrashLog.UseLogFlush(diagnostics.FlushNow);
        LaunchOptions launch = LaunchOptions.Parse(args);
        Qx.Presentation.Services.Settings.SettingsStore.Preload(paths.SettingsFile);
        using DesktopComposition composition = DesktopComposition.Create(launch, paths, diagnostics, DesktopCompositionOptions.Live with { McpPort = overrides.McpPort });
        return BuildAvaloniaApp()
            .AfterSetup(builder => ((App)builder.Instance!).Use(composition))
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        AppBuilder builder = AppBuilder.Configure<App>();
        if (OperatingSystem.IsWindows())
            builder = builder.UseWin32().UseSkia().UseHarfBuzz();
        else
            builder = builder.UsePlatformDetect();
        builder = builder.ConfigureFonts(DesktopComposition.RegisterFonts);
#if DEBUG || QX_DEBUG
        builder = builder.LogToTrace();
#endif
        return builder;
    }
}
