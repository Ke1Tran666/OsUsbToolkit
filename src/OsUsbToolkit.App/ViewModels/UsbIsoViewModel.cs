using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using OsUsbToolkit.App.Infrastructure;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App.ViewModels;

public class UsbIsoViewModel : ObservableObject
{
    private readonly UsbDriveService _usbService = new();
    private readonly IsoManagerService _isoService = new();
    private readonly UnattendGeneratorService _unattendService = new();

    public ObservableCollection<UsbDriveInfo> UsbDrives { get; } = new();
    public ObservableCollection<IsoInfo> IsoFiles { get; } = new();

    private UsbDriveInfo? _selectedUsb;
    public UsbDriveInfo? SelectedUsb
    {
        get => _selectedUsb;
        set
        {
            if (SetProperty(ref _selectedUsb, value) && value != null)
            {
                TargetRootPath = value.DriveLetter;
                RefreshIsos();
            }
        }
    }

    private IsoInfo? _selectedIso;
    public IsoInfo? SelectedIso
    {
        get => _selectedIso;
        set => SetProperty(ref _selectedIso, value);
    }

    private string _targetRootPath = string.Empty;
    public string TargetRootPath
    {
        get => _targetRootPath;
        set
        {
            if (SetProperty(ref _targetRootPath, value))
            {
                RefreshIsos();
            }
        }
    }

    private bool _enablePostInstallHook = true;
    public bool EnablePostInstallHook
    {
        get => _enablePostInstallHook;
        set => SetProperty(ref _enablePostInstallHook, value);
    }

    private bool _computeIsoSha256;
    public bool ComputeIsoSha256
    {
        get => _computeIsoSha256;
        set => SetProperty(ref _computeIsoSha256, value);
    }

    private double _progressValue;
    public double ProgressValue
    {
        get => _progressValue;
        set => SetProperty(ref _progressValue, value);
    }

    private string _statusMessage = "Chọn USB (hoặc thư mục staging) để bắt đầu cấu hình đa ISO.";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private string _ventoyJsonPreview = string.Empty;
    public string VentoyJsonPreview
    {
        get => _ventoyJsonPreview;
        set => SetProperty(ref _ventoyJsonPreview, value);
    }

    private readonly BoundedLogBuffer _logBuffer = new(200);
    public string LogOutput => _logBuffer.Text;

    public Action? OnOpenOfficialIsoDownloader { get; set; }

    public ICommand RefreshUsbCommand { get; }
    public ICommand BrowseStagingFolderCommand { get; }
    public ICommand InitializeUsbCommand { get; }
    public ICommand InstallVentoyCommand { get; }
    public ICommand ImportIsoCommand { get; }
    public ICommand OpenOfficialIsoDownloaderCommand { get; }
    public ICommand RemoveSelectedIsoCommand { get; }
    public ICommand RegenerateVentoyConfigCommand { get; }
    public ICommand OpenUsbFolderCommand { get; }

    public UsbIsoViewModel()
    {
        RefreshUsbCommand = new AsyncRelayCommand(RefreshUsbDrivesAsync);
        BrowseStagingFolderCommand = new RelayCommand(_ => BrowseStagingFolder());
        InitializeUsbCommand = new AsyncRelayCommand(InitializeUsbAsync, () => !string.IsNullOrWhiteSpace(TargetRootPath));
        InstallVentoyCommand = new AsyncRelayCommand(InstallVentoyAsync, () => SelectedUsb != null && SelectedUsb.DiskNumber >= 0);
        ImportIsoCommand = new AsyncRelayCommand(ImportIsosAsync, () => !string.IsNullOrWhiteSpace(TargetRootPath));
        OpenOfficialIsoDownloaderCommand = new RelayCommand(_ => OnOpenOfficialIsoDownloader?.Invoke());
        RemoveSelectedIsoCommand = new RelayCommand(_ => RemoveSelectedIso(), _ => SelectedIso != null);
        RegenerateVentoyConfigCommand = new RelayCommand(_ => SaveVentoyConfig(), _ => !string.IsNullOrWhiteSpace(TargetRootPath));
        OpenUsbFolderCommand = new RelayCommand(_ => OpenTargetFolder(), _ => !string.IsNullOrWhiteSpace(TargetRootPath) && Directory.Exists(TargetRootPath));

        _ = RefreshUsbDrivesAsync();
    }

    public void RefreshIsosPublic() => RefreshIsos();

    public async Task RefreshUsbDrivesAsync()
    {
        StatusMessage = "Đang quét các ổ USB gắn ngoài...";
        var (drives, detectedToolkit) = await Task.Run(() =>
        {
            var found = _usbService.GetRemovableUsbDrives();
            var toolkit = found.Count == 0 ? ToolkitPathResolver.FindToolkitUsbRoot() : null;
            return (found, toolkit);
        });

        UsbDrives.Clear();
        foreach (var d in drives)
        {
            UsbDrives.Add(d);
        }

        if (UsbDrives.Count > 0)
        {
            SelectedUsb = UsbDrives[0];
            AppendLog($"Phát hiện {UsbDrives.Count} USB gắn ngoài.");
        }
        else
        {
            if (!string.IsNullOrEmpty(detectedToolkit))
            {
                TargetRootPath = detectedToolkit;
            }
            StatusMessage = "Chọn USB (hoặc thư mục staging) để bắt đầu cấu hình đa ISO.";
            AppendLog("Chưa phát hiện USB gắn ngoài nào. Bạn có thể cắm USB rồi bấm 'Quét lại' hoặc chọn thư mục thử nghiệm.");
        }
    }

    private void BrowseStagingFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Chọn ổ USB hoặc thư mục staging để kiểm thử cấu trúc USB"
        };
        if (dlg.ShowDialog() == true)
        {
            TargetRootPath = dlg.FolderName;
            AppendLog($"Đã chọn thư mục đích: {TargetRootPath}");
        }
    }

    private void RefreshIsos()
    {
        IsoFiles.Clear();
        if (string.IsNullOrWhiteSpace(TargetRootPath) || !Directory.Exists(TargetRootPath))
        {
            VentoyJsonPreview = "";
            return;
        }

        var scanned = _isoService.ScanIsos(TargetRootPath);
        foreach (var iso in scanned)
        {
            IsoFiles.Add(iso);
        }

        var cfg = _isoService.BuildVentoyConfig(IsoFiles, EnablePostInstallHook);
        VentoyJsonPreview = _isoService.SerializeVentoyConfig(cfg);
        StatusMessage = $"Tìm thấy {IsoFiles.Count} file ISO trên {TargetRootPath}.";
    }

    private async Task InitializeUsbAsync()
    {
        try
        {
            ProgressValue = 20;
            StatusMessage = "Đang khởi tạo cấu trúc USB OS Toolkit...";
            var progress = new Progress<string>(msg => AppendLog(msg));
            await _usbService.InitializeUsbStructureAsync(TargetRootPath, deployCurrentExecutables: true, progress);
            ProgressValue = 100;
            RefreshIsos();
            StatusMessage = "Đã khởi tạo xong cấu trúc USB chuẩn (ISO, Ventoy, Scripts, Catalogs).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi khởi tạo: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi khởi tạo USB", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task InstallVentoyAsync()
    {
        if (SelectedUsb == null) return;

        var confirm = MessageBox.Show(
            $"CẢNH BÁO: Cài đặt Ventoy lên USB '{SelectedUsb.DisplayName}' (Disk {SelectedUsb.DiskNumber}) sẽ XÓA TOÀN BỘ DỮ LIỆU hiện có trên USB này!\n\nBạn có chắc chắn muốn tiếp tục?",
            "Xác nhận cài đặt Ventoy lên USB",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        var dlg = new OpenFileDialog
        {
            Title = "Chọn file Ventoy2Disk.exe (tải từ https://www.ventoy.net)",
            Filter = "Ventoy2Disk|Ventoy2Disk.exe|Executable|*.exe"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ProgressValue = 30;
            StatusMessage = "Đang cài đặt Ventoy bootloader (UEFI + Legacy + Secure Boot)...";
            var logProg = new Progress<string>(msg => AppendLog(msg));
            var (ok, output) = await _usbService.InstallVentoyCliAsync(SelectedUsb.DiskNumber, dlg.FileName, useGpt: true, enableSecureBoot: true, logProg);

            if (ok)
            {
                await Task.Delay(2500);
                await RefreshUsbDrivesAsync();
                if (!string.IsNullOrWhiteSpace(TargetRootPath) && Directory.Exists(TargetRootPath))
                {
                    await _usbService.InitializeUsbStructureAsync(TargetRootPath, deployCurrentExecutables: true, logProg);
                }
                ProgressValue = 100;
                StatusMessage = "Cài đặt Ventoy & khởi tạo Toolkit thành công!";
            }
            else
            {
                ProgressValue = 0;
                StatusMessage = "Cài Ventoy không thành công. Xem log để biết chi tiết.";
                MessageBox.Show(output, "Kết quả Ventoy", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi Ventoy", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task ImportIsosAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Chọn một hoặc nhiều file ISO hệ điều hành (Windows / Linux / WinPE)",
            Filter = "ISO Image (*.iso)|*.iso",
            Multiselect = true
        };
        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0) return;

        try
        {
            foreach (var srcFile in dlg.FileNames)
            {
                var fileName = Path.GetFileName(srcFile);
                var category = IsoManagerService.DetectCategory(srcFile, fileName);
                AppendLog($"Đang nhập ISO [{category}]: {fileName}...");

                var prog = new Progress<(double Percent, string Status)>(p =>
                {
                    ProgressValue = p.Percent;
                    StatusMessage = p.Status;
                });

                var imported = await _isoService.ImportIsoAsync(srcFile, TargetRootPath, category, ComputeIsoSha256, prog);
                AppendLog($"Đã chép xong: {imported.RelativeVentoyPath} ({imported.SizeFormatted})" +
                          (string.IsNullOrEmpty(imported.Sha256) ? "" : $" | SHA256: {imported.Sha256[..12]}..."));
            }

            RefreshIsos();
            SaveVentoyConfig();
            ProgressValue = 100;
            StatusMessage = "Đã nhập xong tất cả file ISO và tự động cập nhật ventoy.json!";
            SystemMemoryOptimizer.TrimMemory(compactLoh: true);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi nhập ISO: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi nhập ISO", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RemoveSelectedIso()
    {
        if (SelectedIso == null) return;
        var res = MessageBox.Show(
            $"Xóa file ISO '{SelectedIso.FileName}' khỏi USB?",
            "Xác nhận xóa ISO",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        try
        {
            if (File.Exists(SelectedIso.FullPath))
            {
                File.Delete(SelectedIso.FullPath);
            }
            AppendLog($"Đã xóa ISO: {SelectedIso.FileName}");
            RefreshIsos();
            SaveVentoyConfig();
        }
        catch (Exception ex)
        {
            AppendLog($"[LỖI] Không thể xóa ISO: {ex.Message}");
        }
    }

    private void SaveVentoyConfig()
    {
        if (string.IsNullOrWhiteSpace(TargetRootPath) || !Directory.Exists(TargetRootPath)) return;
        try
        {
            _unattendService.WriteAllVentoyScripts(TargetRootPath);
            var outPath = _isoService.SaveVentoyConfig(TargetRootPath, IsoFiles, EnablePostInstallHook);
            var cfg = _isoService.BuildVentoyConfig(IsoFiles, EnablePostInstallHook);
            VentoyJsonPreview = _isoService.SerializeVentoyConfig(cfg);
            AppendLog($"Đã cập nhật cấu hình Ventoy tại: {outPath}");
            StatusMessage = "Đã lưu ventoy.json & cập nhật template cài đặt tự động.";
        }
        catch (Exception ex)
        {
            AppendLog($"[LỖI] Lưu ventoy.json thất bại: {ex.Message}");
        }
    }

    private void OpenTargetFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", TargetRootPath) { UseShellExecute = true });
        }
        catch
        {
            // Ignore
        }
    }

    private void AppendLog(string text)
    {
        _logBuffer.AppendLine($"[{DateTime.Now:HH:mm:ss}] {text}");
        OnPropertyChanged(nameof(LogOutput));
    }
}
