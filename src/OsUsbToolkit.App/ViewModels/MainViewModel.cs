using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Input;
using OsUsbToolkit.App.Infrastructure;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App.ViewModels;

public class MainViewModel : ObservableObject
{
    // Lazy-initialized ViewModels: only the active tab consumes RAM, WMI, and I/O
    private UsbIsoViewModel? _usbIso;
    private IsoDownloadViewModel? _isoDownload;
    private HardwareCheckViewModel? _hardwareCheck;
    private BackupViewModel? _backup;
    private DriverViewModel? _driver;
    private SoftwareViewModel? _software;
    private OsResetViewModel? _osReset;
    private int _lastInstallTabIndex;

    public UsbIsoViewModel UsbIso => _usbIso ??= CreateUsbIsoViewModel();
    public IsoDownloadViewModel IsoDownload => _isoDownload ??= CreateIsoDownloadViewModel();
    public HardwareCheckViewModel HardwareCheck => _hardwareCheck ??= new HardwareCheckViewModel();
    public BackupViewModel Backup => _backup ??= new BackupViewModel();
    public DriverViewModel Driver => _driver ??= new DriverViewModel();
    public SoftwareViewModel Software => _software ??= new SoftwareViewModel();
    public OsResetViewModel OsReset => _osReset ??= CreateOsResetViewModel();

    private OsResetViewModel CreateOsResetViewModel()
    {
        return new OsResetViewModel
        {
            OnOpenBackupTab = () => SelectedTabIndex = 3
        };
    }

    private UsbIsoViewModel CreateUsbIsoViewModel()
    {
        var vm = new UsbIsoViewModel
        {
            OnOpenOfficialIsoDownloader = () => SelectedTabIndex = 1
        };
        return vm;
    }

    private IsoDownloadViewModel CreateIsoDownloadViewModel()
    {
        var vm = new IsoDownloadViewModel();
        if (_usbIso != null && !string.IsNullOrWhiteSpace(_usbIso.TargetRootPath))
        {
            vm.TargetUsbRoot = _usbIso.TargetRootPath;
        }
        vm.OnIsoDownloadedToUsb = () =>
        {
            if (!string.IsNullOrWhiteSpace(vm.TargetUsbRoot) && _usbIso != null)
            {
                _usbIso.TargetRootPath = vm.TargetUsbRoot;
                _usbIso.RefreshIsosPublic();
            }
        };
        return vm;
    }

    private int _selectedTabIndex;
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                if (value >= 0 && value <= 5)
                {
                    _lastInstallTabIndex = value;
                }
                if (value == 1)
                {
                    if (_usbIso != null && !string.IsNullOrWhiteSpace(_usbIso.TargetRootPath))
                    {
                        IsoDownload.TargetUsbRoot = _usbIso.TargetRootPath;
                    }
                    IsoDownload.RefreshLocalIsoStatus(logResult: false);
                }
                OnPropertyChanged(nameof(CurrentViewModel));
                OnPropertyChanged(nameof(IsInstallSection));
                OnPropertyChanged(nameof(IsResetSection));
                OnPropertyChanged(nameof(IsUsbTab));
                OnPropertyChanged(nameof(IsIsoDownloadTab));
                OnPropertyChanged(nameof(IsHardwareTab));
                OnPropertyChanged(nameof(IsBackupTab));
                OnPropertyChanged(nameof(IsDriverTab));
                OnPropertyChanged(nameof(IsSoftwareTab));
                OnPropertyChanged(nameof(IsOsResetTab));

                // Gently reclaim unused memory when switching tabs
                SystemMemoryOptimizer.TrimMemory(compactLoh: false, minIntervalMs: 5000);
            }
        }
    }

    public bool IsInstallSection
    {
        get => SelectedTabIndex != 6;
        set { if (value && SelectedTabIndex == 6) SelectedTabIndex = _lastInstallTabIndex; }
    }

    public bool IsResetSection
    {
        get => SelectedTabIndex == 6;
        set { if (value) SelectedTabIndex = 6; }
    }

    public bool IsUsbTab { get => SelectedTabIndex == 0; set { if (value) SelectedTabIndex = 0; } }
    public bool IsIsoDownloadTab { get => SelectedTabIndex == 1; set { if (value) SelectedTabIndex = 1; } }
    public bool IsHardwareTab { get => SelectedTabIndex == 2; set { if (value) SelectedTabIndex = 2; } }
    public bool IsBackupTab { get => SelectedTabIndex == 3; set { if (value) SelectedTabIndex = 3; } }
    public bool IsDriverTab { get => SelectedTabIndex == 4; set { if (value) SelectedTabIndex = 4; } }
    public bool IsSoftwareTab { get => SelectedTabIndex == 5; set { if (value) SelectedTabIndex = 5; } }
    public bool IsOsResetTab { get => SelectedTabIndex == 6; set { if (value) SelectedTabIndex = 6; } }

    public object CurrentViewModel => SelectedTabIndex switch
    {
        0 => UsbIso,
        1 => IsoDownload,
        2 => HardwareCheck,
        3 => Backup,
        4 => Driver,
        5 => Software,
        6 => OsReset,
        _ => UsbIso
    };

    public string StartupModeBanner { get; }
    public bool HasBanner => !string.IsNullOrEmpty(StartupModeBanner);

    private string _toolkitUsbBadge = "USB Toolkit: Đang kiểm tra...";
    public string ToolkitUsbBadge
    {
        get => _toolkitUsbBadge;
        private set => SetProperty(ref _toolkitUsbBadge, value);
    }

    public string AdminStatusBadge { get; }
    public bool IsAdministrator { get; }
    public bool IsNotAdministrator => !IsAdministrator;
    public ICommand RestartAsAdminCommand { get; }

    public MainViewModel(string startupMode)
    {
        IsAdministrator = CheckIsAdministrator();
        AdminStatusBadge = IsAdministrator ? "Quyền: Administrator" : "Quyền: Standard (Dev/VS Code)";
        RestartAsAdminCommand = new RelayCommand(_ => RestartAsAdministrator(), _ => IsNotAdministrator);

        switch (startupMode)
        {
            case "postinstall":
                _selectedTabIndex = 4; // Driver tab first in post-install mode
                StartupModeBanner = "CHẾ ĐỘ SAU CÀI ĐẶT (POST-INSTALL): Thực hiện lần lượt 1. Cài đặt Driver -> 2. Cài Phần mềm cơ bản -> 3. Khôi phục dữ liệu từ USB.";
                break;
            case "preos":
                _selectedTabIndex = 2; // Hardware Check tab
                _lastInstallTabIndex = 2;
                StartupModeBanner = "CHẾ ĐỘ TIỀN CÀI ĐẶT (PRE-OS): Kiểm tra cấu hình phù hợp và sao lưu dữ liệu an toàn trước khi cài đặt hệ điều hành.";
                break;
            case "reset":
                _selectedTabIndex = 6; // OS Factory Reset tab
                _lastInstallTabIndex = 0;
                StartupModeBanner = "CHẾ ĐỘ THIẾT LẬP LẠI HỆ ĐIỀU HÀNH: Đưa Windows về trạng thái mặc định ban đầu tự động hoàn toàn.";
                break;
            default:
                _selectedTabIndex = 0;
                _lastInstallTabIndex = 0;
                StartupModeBanner = string.Empty;
                break;
        }

        // Detect Toolkit USB off the UI thread so window opens instantaneously
        _ = DetectToolkitUsbAsync();
    }

    private async Task DetectToolkitUsbAsync()
    {
        var detectedUsb = await Task.Run(ToolkitPathResolver.FindToolkitUsbRoot);
        ToolkitUsbBadge = detectedUsb != null
            ? $"USB Toolkit: {detectedUsb}"
            : "USB Toolkit: Chưa phát hiện phân vùng đã khởi tạo";
    }

    private static bool CheckIsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static void RestartAsAdministrator()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath)) return;

            var args = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = args,
                UseShellExecute = true,
                Verb = "runas"
            });
            Application.Current?.Shutdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Không thể khởi động lại với quyền Administrator:\n{ex.Message}", "OS USB Toolkit", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
