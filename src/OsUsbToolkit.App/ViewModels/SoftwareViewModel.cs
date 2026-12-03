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

    private string _installStatus = "Chờ cài đặt";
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

    private string _statusMessage = "Tick chọn các phần mềm cơ bản cần thiết rồi bấm 'Cài đặt hàng loạt'.";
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

    private readonly StringBuilder _logBuilder = new();
    public string LogOutput => _logBuilder.ToString();

    public ICommand SelectDefaultCommand { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand SelectNoneCommand { get; }
    public ICommand InstallSelectedCommand { get; }
    public ICommand OpenOfflineAppsFolderCommand { get; }

    public SoftwareViewModel()
    {
        SelectDefaultCommand = new RelayCommand(_ => ApplyPreset("default"));
        SelectAllCommand = new RelayCommand(_ => ApplyPreset("all"));
        SelectNoneCommand = new RelayCommand(_ => ApplyPreset("none"));
        InstallSelectedCommand = new AsyncRelayCommand(InstallSelectedAsync);
        OpenOfflineAppsFolderCommand = new RelayCommand(_ => OpenOfflineAppsFolder());

        LoadCatalog();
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

    private void ApplyPreset(string preset)
    {
        foreach (var row in SoftwareRows)
        {
            row.IsSelected = preset switch
            {
                "all" => true,
                "none" => false,
                _ => row.Item.IsDefaultSelected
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
        foreach (var r in selectedRows) r.InstallStatus = "Đang chờ...";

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
                    row.InstallStatus = res.Success
                        ? $"Thành công ({res.MethodUsed})"
                        : $"Thất bại: {res.Message}";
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
        _logBuilder.AppendLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
        OnPropertyChanged(nameof(LogOutput));
    }
}
