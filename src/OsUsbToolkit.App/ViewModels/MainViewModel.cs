using System.Security.Principal;
using OsUsbToolkit.App.Infrastructure;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App.ViewModels;

public class MainViewModel : ObservableObject
{
    public UsbIsoViewModel UsbIso { get; } = new();
    public IsoDownloadViewModel IsoDownload { get; } = new();
    public HardwareCheckViewModel HardwareCheck { get; } = new();
    public BackupViewModel Backup { get; } = new();
    public DriverViewModel Driver { get; } = new();
    public SoftwareViewModel Software { get; } = new();

    private int _selectedTabIndex;
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                if (value == 1 && !string.IsNullOrWhiteSpace(UsbIso.TargetRootPath))
                {
                    IsoDownload.TargetUsbRoot = UsbIso.TargetRootPath;
                }
                OnPropertyChanged(nameof(CurrentViewModel));
                OnPropertyChanged(nameof(IsUsbTab));
                OnPropertyChanged(nameof(IsIsoDownloadTab));
                OnPropertyChanged(nameof(IsHardwareTab));
                OnPropertyChanged(nameof(IsBackupTab));
                OnPropertyChanged(nameof(IsDriverTab));
                OnPropertyChanged(nameof(IsSoftwareTab));
            }
        }
    }

    public bool IsUsbTab { get => SelectedTabIndex == 0; set { if (value) SelectedTabIndex = 0; } }
    public bool IsIsoDownloadTab { get => SelectedTabIndex == 1; set { if (value) SelectedTabIndex = 1; } }
    public bool IsHardwareTab { get => SelectedTabIndex == 2; set { if (value) SelectedTabIndex = 2; } }
    public bool IsBackupTab { get => SelectedTabIndex == 3; set { if (value) SelectedTabIndex = 3; } }
    public bool IsDriverTab { get => SelectedTabIndex == 4; set { if (value) SelectedTabIndex = 4; } }
    public bool IsSoftwareTab { get => SelectedTabIndex == 5; set { if (value) SelectedTabIndex = 5; } }

    public object CurrentViewModel => SelectedTabIndex switch
    {
        0 => UsbIso,
        1 => IsoDownload,
        2 => HardwareCheck,
        3 => Backup,
        4 => Driver,
        5 => Software,
        _ => UsbIso
    };

    public string StartupModeBanner { get; }
    public bool HasBanner => !string.IsNullOrEmpty(StartupModeBanner);
    public string ToolkitUsbBadge { get; }
    public string AdminStatusBadge { get; }

    public MainViewModel(string startupMode)
    {
        bool isAdmin = CheckIsAdministrator();
        AdminStatusBadge = isAdmin ? "Quyền: Administrator" : "Quyền: Standard (một số tính năng bị hạn chế)";

        var detectedUsb = ToolkitPathResolver.FindToolkitUsbRoot();
        ToolkitUsbBadge = detectedUsb != null
            ? $"USB Toolkit: {detectedUsb}"
            : "USB Toolkit: Chưa phát hiện phân vùng đã khởi tạo";

        // Sync USB target root & refresh ISO list after official download completes
        if (!string.IsNullOrWhiteSpace(UsbIso.TargetRootPath))
        {
            IsoDownload.TargetUsbRoot = UsbIso.TargetRootPath;
        }
        UsbIso.OnOpenOfficialIsoDownloader = () => SelectedTabIndex = 1;
        IsoDownload.OnIsoDownloadedToUsb = () =>
        {
            if (!string.IsNullOrWhiteSpace(IsoDownload.TargetUsbRoot))
            {
                UsbIso.TargetRootPath = IsoDownload.TargetUsbRoot;
                UsbIso.RefreshIsosPublic();
            }
        };

        switch (startupMode)
        {
            case "postinstall":
                SelectedTabIndex = 4; // Driver tab first in post-install mode
                StartupModeBanner = "CHẾ ĐỘ SAU CÀI ĐẶT (POST-INSTALL): Thực hiện lần lượt 1. Cài đặt Driver -> 2. Cài Phần mềm cơ bản -> 3. Khôi phục dữ liệu từ USB.";
                break;
            case "preos":
                SelectedTabIndex = 2; // Hardware Check tab
                StartupModeBanner = "CHẾ ĐỘ TIỀN CÀI ĐẶT (PRE-OS): Kiểm tra cấu hình phù hợp và sao lưu dữ liệu an toàn trước khi cài đặt hệ điều hành.";
                break;
            default:
                SelectedTabIndex = 0;
                StartupModeBanner = string.Empty;
                break;
        }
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
}
