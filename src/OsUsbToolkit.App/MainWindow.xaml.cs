using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using OsUsbToolkit.App.ViewModels;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App;

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public MainWindow(string startupMode = "default")
    {
        InitializeComponent();
        FitToWorkArea();
        DataContext = new MainViewModel(startupMode);
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized)
            {
                SystemMemoryOptimizer.TrimMemory(compactLoh: false, minIntervalMs: 1000);
            }
        };
    }

    /// <summary>
    /// Ensures the window fits cleanly on smaller displays (e.g. 1024x768 WinPE, 1366x768 laptops).
    /// </summary>
    private void FitToWorkArea()
    {
        try
        {
            var workArea = SystemParameters.WorkArea;
            if (workArea.Width > 0 && workArea.Height > 0)
            {
                double maxW = workArea.Width * 0.94;
                double maxH = workArea.Height * 0.94;
                if (Width > maxW) Width = Math.Max(MinWidth, maxW);
                if (Height > maxH) Height = Math.Max(MinHeight, maxH);
            }
        }
        catch
        {
            // Keep default dimensions
        }
    }

    private void EnableDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                int useDark = 1;
                if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)) != 0)
                {
                    _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
                }
            }
        }
        catch
        {
            // Ignore on Windows 7/8/WinPE where DWM dark attribute is unavailable
        }
    }
}
