using System.Collections;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                $"Đã xảy ra lỗi giao diện:\n{args.Exception.Message}",
                "OS USB Toolkit - Lỗi",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        string startupMode = "default";
        bool forceLowMem = false;
        bool forceSoftwareRender = false;

        foreach (var arg in e.Args)
        {
            if (arg.StartsWith("--mode=", StringComparison.OrdinalIgnoreCase))
            {
                startupMode = arg["--mode=".Length..].Trim().ToLowerInvariant();
            }
            else if (arg.Equals("--low-mem", StringComparison.OrdinalIgnoreCase))
            {
                forceLowMem = true;
            }
            else if (arg.Equals("--software-render", StringComparison.OrdinalIgnoreCase))
            {
                forceSoftwareRender = true;
            }
        }

        ConfigureAdaptivePerformance(forceLowMem, forceSoftwareRender);

        base.OnStartup(e);

        // Freeze all Freezable resources (brushes/geometries) to cut WPF memory & layout overhead
        FreezeResourceDictionary(Resources);

        var window = new MainWindow(startupMode);
        window.Show();
    }

    private static void ConfigureAdaptivePerformance(bool forceLowMem, bool forceSoftwareRender)
    {
        try
        {
            int renderingTier = RenderCapability.Tier >> 16;
            bool isLowRam = forceLowMem || SystemMemoryOptimizer.IsLowMemoryMachine;

            // Tier 0 = No DirectX hardware acceleration (WinPE, bare VMs, RDP, missing GPU driver)
            if (forceSoftwareRender || renderingTier == 0)
            {
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }

            // Cap animation frame rate to 30 FPS on low-RAM or software-rendered systems for smooth CPU usage
            if (isLowRam || renderingTier == 0 || forceSoftwareRender)
            {
                Timeline.DesiredFrameRateProperty.OverrideMetadata(
                    typeof(Timeline),
                    new FrameworkPropertyMetadata { DefaultValue = 30 });
            }
        }
        catch
        {
            // Keep WPF defaults if platform metadata override fails
        }
    }

    private static void FreezeResourceDictionary(ResourceDictionary? dictionary)
    {
        if (dictionary == null) return;

        foreach (var merged in dictionary.MergedDictionaries)
        {
            FreezeResourceDictionary(merged);
        }

        foreach (DictionaryEntry entry in dictionary)
        {
            if (entry.Value is Freezable freezable && freezable.CanFreeze && !freezable.IsFrozen)
            {
                freezable.Freeze();
            }
        }
    }
}
