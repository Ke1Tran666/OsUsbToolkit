using System.Windows;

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

        base.OnStartup(e);

        string startupMode = "default";
        foreach (var arg in e.Args)
        {
            if (arg.StartsWith("--mode=", StringComparison.OrdinalIgnoreCase))
            {
                startupMode = arg["--mode=".Length..].Trim().ToLowerInvariant();
            }
        }

        var window = new MainWindow(startupMode);
        window.Show();
    }
}
