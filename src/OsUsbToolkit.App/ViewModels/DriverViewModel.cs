using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using OsUsbToolkit.App.Infrastructure;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App.ViewModels;

public class DriverViewModel : ObservableObject
{
    private readonly DriverManagerService _driverService = new();

    public ObservableCollection<DriverDeviceInfo> ProblemDevices { get; } = new();

    private string _internetStatus = "Đang kiểm tra...";
    public string InternetStatus
    {
        get => _internetStatus;
        set => SetProperty(ref _internetStatus, value);
    }

    private string _offlineDriversPath = ToolkitPathResolver.GetOfflineDriversDir();
    public string OfflineDriversPath
    {
        get => _offlineDriversPath;
        set => SetProperty(ref _offlineDriversPath, value);
    }

    private string _statusSummary = "Bấm 'Quét thiết bị' hoặc 'Tự động cài Driver đầy đủ (Hybrid)'.";
    public string StatusSummary
    {
        get => _statusSummary;
        set => SetProperty(ref _statusSummary, value);
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    private readonly BoundedLogBuffer _logBuffer = new(200);
    public string LogOutput => _logBuffer.Text;

    public ICommand ScanDevicesCommand { get; }
    public ICommand RunHybridAutoInstallCommand { get; }
    public ICommand InstallOfflineOnlyCommand { get; }
    public ICommand InstallOnlineOnlyCommand { get; }
    public ICommand OpenOfflineDriversFolderCommand { get; }

    public DriverViewModel()
    {
        ScanDevicesCommand = new AsyncRelayCommand(ScanDevicesAsync);
        RunHybridAutoInstallCommand = new AsyncRelayCommand(RunHybridAutoInstallAsync);
        InstallOfflineOnlyCommand = new AsyncRelayCommand(InstallOfflineOnlyAsync);
        InstallOnlineOnlyCommand = new AsyncRelayCommand(InstallOnlineOnlyAsync);
        OpenOfflineDriversFolderCommand = new RelayCommand(_ => OpenOfflineFolder());

        _ = ScanDevicesAsync();
    }

    public async Task ScanDevicesAsync()
    {
        IsBusy = true;
        try
        {
            var hasNet = await _driverService.CheckInternetConnectivityAsync();
            InternetStatus = hasNet ? "Đã kết nối Internet (Sẵn sàng tải driver)" : "Chưa có Internet (Sẽ ưu tiên Driver mạng Offline trên USB)";

            var devices = await _driverService.ScanProblemDevicesAsync();
            ProblemDevices.Clear();
            foreach (var d in devices) ProblemDevices.Add(d);

            StatusSummary = ProblemDevices.Count == 0
                ? "Tuyệt vời! Không phát hiện thiết bị thiếu driver (chấm than vàng). Bạn vẫn có thể kiểm tra driver mới hơn từ Windows Update."
                : $"Phát hiện {ProblemDevices.Count} thiết bị thiếu driver hoặc đang báo lỗi.";
            AppendLog($"Quét xong thiết bị: {ProblemDevices.Count} thiết bị cần xử lý | Mạng: {(hasNet ? "Online" : "Offline")}.");
        }
        finally
        {
            IsBusy = false;
            SystemMemoryOptimizer.TrimMemory(compactLoh: false);
        }
    }

    private async Task RunHybridAutoInstallAsync()
    {
        IsBusy = true;
        try
        {
            StatusSummary = "Đang chạy quy trình tự động cài đặt Driver (Hybrid)...";
            var prog = new Progress<string>(msg => AppendLog(msg));
            var summary = await _driverService.RunHybridAutoDriverInstallAsync(OfflineDriversPath, prog);

            await ScanDevicesAsync();
            StatusSummary = $"Hoàn tất! Offline: {summary.OfflineDriversInstalled} gói | Windows Update: {summary.WindowsUpdateDriversInstalled} gói.";

            if (summary.RebootRequired)
            {
                var res = MessageBox.Show(
                    "Một số driver mới cài đặt yêu cầu khởi động lại máy để có hiệu lực.\nBạn có muốn khởi động lại ngay không?",
                    "Yêu cầu khởi động lại",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (res == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 5") { CreateNoWindow = true, UseShellExecute = false });
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[LỖI] {ex.Message}");
            StatusSummary = $"Lỗi cài đặt driver: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            SystemMemoryOptimizer.TrimMemory(compactLoh: false);
        }
    }

    private async Task InstallOfflineOnlyAsync()
    {
        IsBusy = true;
        try
        {
            var prog = new Progress<string>(msg => AppendLog(msg));
            var (count, _) = await _driverService.InstallOfflineDriversAsync(OfflineDriversPath, prog);
            await ScanDevicesAsync();
            StatusSummary = $"Đã xử lý {count} gói driver offline từ USB.";
        }
        finally
        {
            IsBusy = false;
            SystemMemoryOptimizer.TrimMemory(compactLoh: false);
        }
    }

    private async Task InstallOnlineOnlyAsync()
    {
        IsBusy = true;
        try
        {
            var prog = new Progress<string>(msg => AppendLog(msg));
            var (count, reboot) = await _driverService.InstallWindowsUpdateDriversAsync(prog);
            await ScanDevicesAsync();
            StatusSummary = $"Windows Update đã cài {count} driver." + (reboot ? " (Cần khởi động lại)" : "");
        }
        finally
        {
            IsBusy = false;
            SystemMemoryOptimizer.TrimMemory(compactLoh: false);
        }
    }

    private void OpenOfflineFolder()
    {
        try
        {
            Directory.CreateDirectory(OfflineDriversPath);
            Process.Start(new ProcessStartInfo("explorer.exe", OfflineDriversPath) { UseShellExecute = true });
        }
        catch
        {
            // Ignore
        }
    }

    private void AppendLog(string msg)
    {
        _logBuffer.AppendLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
        OnPropertyChanged(nameof(LogOutput));
    }
}
