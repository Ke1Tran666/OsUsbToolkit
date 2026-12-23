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

public class SelectableSoftwareRow : ObservableObject
{
    public SoftwareItem Item { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    private bool _isInstalled;
    public bool IsInstalled
    {
        get => _isInstalled;
        set => SetProperty(ref _isInstalled, value);
    }

    private string _statusKind = "Pending"; // Installed, Pending, Installing, Success, Failed
    public string StatusKind
    {
        get => _statusKind;
        set => SetProperty(ref _statusKind, value);
    }

    private string _installStatus = "Đang kiểm tra...";
    public string InstallStatus
    {
        get => _installStatus;
        set => SetProperty(ref _installStatus, value);
    }

    public bool HasOfflinePackage { get; }
    public string OfflineBadge => HasOfflinePackage ? "Có sẵn trên USB" : "Tải Online (WinGet)";

    public SelectableSoftwareRow(SoftwareItem item, string offlineAppsDir)
    {
        Item = item;
        _isSelected = item.IsDefaultSelected;
        HasOfflinePackage = SoftwareInstallerService.ResolveOfflineInstallerPath(item, offlineAppsDir) != null;
    }

    public void ApplyDetection(InstalledAppDetection detection)
    {
        IsInstalled = detection.IsInstalled;
        if (detection.IsInstalled)
        {
            StatusKind = "Installed";
            var shortVer = string.IsNullOrWhiteSpace(detection.DetectedVersion)
                ? ""
                : $" ({TruncateVersion(detection.DetectedVersion)})";
            InstallStatus = $"Đã cài đặt{shortVer}";
            IsSelected = false; // Auto-uncheck already installed software
        }
        else
        {
            StatusKind = "Pending";
            InstallStatus = "Chưa cài đặt";
            IsSelected = Item.IsDefaultSelected;
        }
    }

    private static string TruncateVersion(string ver)
    {
        ver = ver.Trim();
        return ver.Length > 16 ? ver[..16] : ver;
    }
}

public class SoftwareViewModel : ObservableObject
{
    private readonly SoftwareInstallerService _installer = new();

    public ObservableCollection<SelectableSoftwareRow> SoftwareRows { get; } = new();

    public SoftwareInstallMode[] AvailableModes { get; } =
    {
        SoftwareInstallMode.Hybrid,
        SoftwareInstallMode.OnlineOnly,
        SoftwareInstallMode.OfflineOnly
    };

    private SoftwareInstallMode _selectedMode = SoftwareInstallMode.Hybrid;
    public SoftwareInstallMode SelectedMode
    {
        get => _selectedMode;
        set => SetProperty(ref _selectedMode, value);
    }

    private string _offlineAppsDir = ToolkitPathResolver.GetOfflineAppsDir();
    public string OfflineAppsDir
    {
        get => _offlineAppsDir;
        set => SetProperty(ref _offlineAppsDir, value);
    }

    private string _statusMessage = "Đang quét các phần mềm đã cài đặt trên máy...";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private bool _isInstalling;
    public bool IsInstalling
    {
        get => _isInstalling;
        set => SetProperty(ref _isInstalling, value);
    }

    private readonly BoundedLogBuffer _logBuffer = new(200);
    public string LogOutput => _logBuffer.Text;

    public ICommand ScanInstalledCommand { get; }
    public ICommand SelectDefaultCommand { get; }
    public ICommand SelectMissingCommand { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand SelectNoneCommand { get; }
    public ICommand InstallSelectedCommand { get; }
    public ICommand OpenOfflineAppsFolderCommand { get; }

    public SoftwareViewModel()
    {
        ScanInstalledCommand = new AsyncRelayCommand(ScanInstalledSoftwareAsync);
        SelectDefaultCommand = new RelayCommand(_ => ApplyPreset("default"));
        SelectMissingCommand = new RelayCommand(_ => ApplyPreset("missing"));
        SelectAllCommand = new RelayCommand(_ => ApplyPreset("all"));
        SelectNoneCommand = new RelayCommand(_ => ApplyPreset("none"));
        InstallSelectedCommand = new AsyncRelayCommand(InstallSelectedAsync);
        OpenOfflineAppsFolderCommand = new RelayCommand(_ => OpenOfflineAppsFolder());

        LoadCatalog();
        _ = ScanInstalledSoftwareAsync();
    }

    private void LoadCatalog()
    {
        SoftwareRows.Clear();
        var items = _installer.LoadCatalog();
        foreach (var item in items)
        {
            SoftwareRows.Add(new SelectableSoftwareRow(item, OfflineAppsDir));
        }
        AppendLog($"Đã nạp danh mục {SoftwareRows.Count} phần mềm cơ bản.");
    }

    public async Task ScanInstalledSoftwareAsync()
    {
        StatusMessage = "Đang quét Registry & thư mục cài đặt để kiểm tra phần mềm đã có trên máy...";
        try
        {
            var detections = await _installer.DetectInstalledSoftwareAsync(SoftwareRows.Select(r => r.Item));
            int installedCount = 0;

            foreach (var row in SoftwareRows)
            {
                if (detections.TryGetValue(row.Item.Id, out var det))
                {
                    row.ApplyDetection(det);
                    if (det.IsInstalled) installedCount++;
                }
            }

            int missingCount = SoftwareRows.Count - installedCount;
            StatusMessage = $"Quét hoàn tất: Đã cài đặt {installedCount}/{SoftwareRows.Count} phần mềm • Chưa cài: {missingCount} (đã tự bỏ chọn phần mềm đã cài).";
            AppendLog($"Quét phần mềm trên máy: {installedCount} đã cài đặt, {missingCount} chưa cài.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi quét phần mềm đã cài: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
        }
    }

    private void ApplyPreset(string preset)
    {
        foreach (var row in SoftwareRows)
        {
            row.IsSelected = preset switch
            {
                "all" => true,
                "none" => false,
                "missing" => !row.IsInstalled,
                _ => row.Item.IsDefaultSelected && !row.IsInstalled
            };
        }
    }

    private async Task InstallSelectedAsync()
    {
        var selectedRows = SoftwareRows.Where(r => r.IsSelected).ToList();
        if (selectedRows.Count == 0)
        {
            MessageBox.Show("Hãy chọn ít nhất 1 phần mềm để cài đặt.", "Chưa chọn phần mềm", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        IsInstalling = true;
        foreach (var r in selectedRows)
        {
            r.StatusKind = "Installing";
            r.InstallStatus = "Đang cài đặt...";
        }

        try
        {
            StatusMessage = $"Đang cài đặt {selectedRows.Count} phần mềm ở chế độ {SelectedMode}...";
            var prog = new Progress<string>(msg => AppendLog(msg));

            var results = await _installer.InstallBatchAsync(
                selectedRows.Select(r => r.Item),
                SelectedMode,
                OfflineAppsDir,
                prog);

            foreach (var res in results)
            {
                var row = selectedRows.FirstOrDefault(r => r.Item.Id == res.Item.Id);
                if (row != null)
                {
                    if (res.Success)
                    {
                        row.IsInstalled = true;
                        row.IsSelected = false;
                        row.StatusKind = "Success";
                        row.InstallStatus = $"Đã cài ({res.MethodUsed})";
                    }
                    else
                    {
                        row.StatusKind = "Failed";
                        row.InstallStatus = $"Thất bại: {res.Message}";
                    }
                }
            }

            int ok = results.Count(r => r.Success);
            StatusMessage = $"Hoàn tất cài đặt: {ok}/{results.Count} phần mềm thành công.";
        }
        catch (Exception ex)
        {
            AppendLog($"[LỖI] {ex.Message}");
            StatusMessage = $"Lỗi cài đặt: {ex.Message}";
        }
        finally
        {
            IsInstalling = false;
            SystemMemoryOptimizer.TrimMemory(compactLoh: false);
        }
    }

    private void OpenOfflineAppsFolder()
    {
        try
        {
            Directory.CreateDirectory(OfflineAppsDir);
            Process.Start(new ProcessStartInfo("explorer.exe", OfflineAppsDir) { UseShellExecute = true });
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
