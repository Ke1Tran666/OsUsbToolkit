using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using OsUsbToolkit.App.Infrastructure;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App.ViewModels;

public class BackupViewModel : ObservableObject
{
    private readonly BackupService _backupService = new();
    private CancellationTokenSource? _cts;

    public ObservableCollection<BackupSourceItem> Sources { get; } = new();
    public ObservableCollection<string> DiscoveredManifests { get; } = new();
    public ObservableCollection<string> AvailableDrives { get; } = new();

    private string _customScanPath = string.Empty;
    public string CustomScanPath
    {
        get => _customScanPath;
        set => SetProperty(ref _customScanPath, value);
    }

    private string? _selectedQuickDrive;
    public string? SelectedQuickDrive
    {
        get => _selectedQuickDrive;
        set
        {
            if (SetProperty(ref _selectedQuickDrive, value) && !string.IsNullOrWhiteSpace(value))
            {
                // Extract drive root e.g. "D:\" from "D:\ (Data - 230 GB)"
                var idx = value.IndexOf(' ');
                CustomScanPath = idx > 0 ? value[..idx] : value;
            }
        }
    }

    private bool _replaceListOnCustomScan = true;
    public bool ReplaceListOnCustomScan
    {
        get => _replaceListOnCustomScan;
        set => SetProperty(ref _replaceListOnCustomScan, value);
    }

    private string _destinationFolder = string.Empty;
    public string DestinationFolder
    {
        get => _destinationFolder;
        set => SetProperty(ref _destinationFolder, value);
    }

    private string _selectedManifestPath = string.Empty;
    public string SelectedManifestPath
    {
        get => _selectedManifestPath;
        set => SetProperty(ref _selectedManifestPath, value);
    }

    private bool _includeWifiProfiles = true;
    public bool IncludeWifiProfiles
    {
        get => _includeWifiProfiles;
        set => SetProperty(ref _includeWifiProfiles, value);
    }

    private bool _includeExportedDrivers;
    public bool IncludeExportedDrivers
    {
        get => _includeExportedDrivers;
        set => SetProperty(ref _includeExportedDrivers, value);
    }

    private bool _verifySha256 = true;
    public bool VerifySha256
    {
        get => _verifySha256;
        set => SetProperty(ref _verifySha256, value);
    }

    private double _progressPercent;
    public double ProgressPercent
    {
        get => _progressPercent;
        set => SetProperty(ref _progressPercent, value);
    }

    private string _statusMessage = "Chọn dữ liệu User mặc định hoặc quét toàn bộ một ổ đĩa / thư mục chỉ định (vd: D:\\) để sao lưu.";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private readonly StringBuilder _logBuilder = new();
    public string LogOutput => _logBuilder.ToString();

    public ICommand RescanSourcesCommand { get; }
    public ICommand BrowseCustomScanPathCommand { get; }
    public ICommand ScanCustomPathCommand { get; }
    public ICommand AddCustomFolderCommand { get; }
    public ICommand SelectAllSourcesCommand { get; }
    public ICommand ClearSelectionSourcesCommand { get; }
    public ICommand BrowseDestinationCommand { get; }
    public ICommand StartBackupCommand { get; }
    public ICommand CancelOperationCommand { get; }
    public ICommand BrowseManifestCommand { get; }
    public ICommand RestoreBackupCommand { get; }

    public BackupViewModel()
    {
        RescanSourcesCommand = new AsyncRelayCommand(DiscoverSourcesAsync);
        BrowseCustomScanPathCommand = new RelayCommand(_ => BrowseCustomScanPath());
        ScanCustomPathCommand = new AsyncRelayCommand(ScanCustomPathAsync, () => !string.IsNullOrWhiteSpace(CustomScanPath));
        AddCustomFolderCommand = new RelayCommand(_ => AddCustomFolder());
        SelectAllSourcesCommand = new RelayCommand(_ => SetAllSelection(true));
        ClearSelectionSourcesCommand = new RelayCommand(_ => SetAllSelection(false));
        BrowseDestinationCommand = new RelayCommand(_ => BrowseDestination());
        StartBackupCommand = new AsyncRelayCommand(StartBackupAsync, () => !string.IsNullOrWhiteSpace(DestinationFolder));
        CancelOperationCommand = new RelayCommand(_ => _cts?.Cancel(), _ => _cts != null);
        BrowseManifestCommand = new RelayCommand(_ => BrowseManifest());
        RestoreBackupCommand = new AsyncRelayCommand(RestoreBackupAsync, () => File.Exists(SelectedManifestPath));

        RefreshAvailableDrives();

        var usbRoot = ToolkitPathResolver.FindToolkitUsbRoot();
        DestinationFolder = usbRoot != null
            ? Path.Combine(usbRoot, "Backups")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OsUsbBackups");

        _ = DiscoverSourcesAsync();
        ScanAvailableManifests();
    }

    private void RefreshAvailableDrives()
    {
        AvailableDrives.Clear();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel;
                var totalGb = drive.TotalSize / (1024.0 * 1024.0 * 1024.0);
                AvailableDrives.Add($"{drive.Name} ({label} - {totalGb:F0} GB)");
            }
            catch
            {
                // Ignore inaccessible drive
            }
        }

        // Pre-select D:\ if present for quick convenience, otherwise first drive
        var nonSystem = AvailableDrives.FirstOrDefault(d => !d.StartsWith("C:\\", StringComparison.OrdinalIgnoreCase));
        SelectedQuickDrive = nonSystem ?? AvailableDrives.FirstOrDefault();
    }

    private void BrowseCustomScanPath()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Chọn ổ đĩa (vd: D:\\) hoặc thư mục chỉ định để quét toàn bộ tệp"
        };
        if (dlg.ShowDialog() == true)
        {
            CustomScanPath = dlg.FolderName;
        }
    }

    private async Task ScanCustomPathAsync()
    {
        var target = CustomScanPath?.Trim();
        if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target))
        {
            MessageBox.Show($"Không tìm thấy thư mục hoặc ổ đĩa: {target}", "Đường dẫn không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _cts = new CancellationTokenSource();
        CommandManager.InvalidateRequerySuggested();
        ProgressPercent = 0;

        try
        {
            AppendLog($"Bắt đầu quét toàn bộ thư mục & tệp trong: {target}");
            StatusMessage = $"Đang quét {target}... (có thể bấm Hủy nếu ổ dung lượng quá lớn)";

            var statusProg = new Progress<string>(msg => StatusMessage = msg);
            var scannedItems = await _backupService.ScanCustomRootAsync(target, statusProg, _cts.Token);

            if (ReplaceListOnCustomScan)
            {
                Sources.Clear();
            }

            foreach (var item in scannedItems)
            {
                if (!Sources.Any(s => s.SourcePath.Equals(item.SourcePath, StringComparison.OrdinalIgnoreCase)))
                {
                    Sources.Add(item);
                }
            }

            long totalBytes = scannedItems.Sum(i => i.EstimatedBytes);
            int totalFiles = scannedItems.Sum(i => i.EstimatedFiles);
            StatusMessage = $"Quét xong {target}: tìm thấy {scannedItems.Count} mục ({totalFiles:N0} tệp — {BackupSourceItem.FormatBytes(totalBytes)}).";
            AppendLog($"Quét hoàn tất {target}: {scannedItems.Count} mục, {totalFiles:N0} tệp ({BackupSourceItem.FormatBytes(totalBytes)}).");
            ProgressPercent = 100;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = $"Đã hủy quét {target}.";
            AppendLog($"Người dùng đã hủy tiến trình quét {target}.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi quét thư mục: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi quét thư mục", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task DiscoverSourcesAsync()
    {
        StatusMessage = "Đang quét dung lượng các thư mục dữ liệu người dùng mặc định...";
        var discovered = await Task.Run(() => _backupService.DiscoverUserDataSources());
        Sources.Clear();
        foreach (var item in discovered)
        {
            Sources.Add(item);
        }

        long totalSelected = Sources.Where(s => s.IsSelected).Sum(s => s.EstimatedBytes);
        int totalFiles = Sources.Where(s => s.IsSelected).Sum(s => s.EstimatedFiles);
        StatusMessage = $"Dữ liệu User mặc định: {Sources.Count} mục • Đang chọn: {totalFiles:N0} tệp ({BackupSourceItem.FormatBytes(totalSelected)}).";
    }

    private void SetAllSelection(bool selected)
    {
        foreach (var s in Sources)
        {
            s.IsSelected = selected;
        }
    }

    private void AddCustomFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Chọn thêm 1 thư mục cụ thể vào danh sách sao lưu" };
        if (dlg.ShowDialog() != true) return;

        var path = dlg.FolderName;
        if (Sources.Any(s => s.SourcePath.Equals(path, StringComparison.OrdinalIgnoreCase))) return;

        Sources.Add(new BackupSourceItem
        {
            Name = $"Tùy chọn: {Path.GetFileName(path)}",
            SourcePath = path,
            Category = $"Custom_{Path.GetFileName(path)}",
            IsSelected = true
        });
        AppendLog($"Đã thêm thư mục tùy chọn: {path}");
    }

    private void BrowseDestination()
    {
        var dlg = new OpenFolderDialog { Title = "Chọn ổ đĩa ngoài / phân vùng khác / USB để lưu bản sao lưu" };
        if (dlg.ShowDialog() == true)
        {
            DestinationFolder = dlg.FolderName;
            ScanAvailableManifests();
        }
    }

    private void ScanAvailableManifests()
    {
        DiscoveredManifests.Clear();
        if (!string.IsNullOrWhiteSpace(DestinationFolder) && Directory.Exists(DestinationFolder))
        {
            try
            {
                foreach (var mf in Directory.EnumerateFiles(DestinationFolder, "backup_manifest.json", SearchOption.AllDirectories))
                {
                    DiscoveredManifests.Add(mf);
                }
            }
            catch
            {
                // Ignore
            }
        }
        if (DiscoveredManifests.Count > 0 && string.IsNullOrWhiteSpace(SelectedManifestPath))
        {
            SelectedManifestPath = DiscoveredManifests[0];
        }
    }

    private async Task StartBackupAsync()
    {
        if (!Sources.Any(s => s.IsSelected))
        {
            MessageBox.Show("Hãy chọn ít nhất 1 mục dữ liệu cần sao lưu.", "Chưa chọn dữ liệu", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _cts = new CancellationTokenSource();
        CommandManager.InvalidateRequerySuggested();
        ProgressPercent = 0;

        try
        {
            AppendLog($"Bắt đầu sao lưu dữ liệu vào: {DestinationFolder}");
            var prog = new Progress<BackupProgress>(p =>
            {
                ProgressPercent = p.Percentage;
                StatusMessage = p.StatusMessage;
            });

            var manifest = await _backupService.CreateBackupAsync(
                Sources,
                DestinationFolder,
                IncludeWifiProfiles,
                IncludeExportedDrivers,
                VerifySha256,
                prog,
                _cts.Token);

            AppendLog($"SAO LƯU THÀNH CÔNG: {manifest.BackupId} — {manifest.TotalFiles:N0} tệp ({BackupSourceItem.FormatBytes(manifest.TotalBytes)}), bỏ qua: {manifest.SkippedFiles}.");
            foreach (var w in manifest.Warnings.Take(10))
            {
                AppendLog($"  [Cảnh báo] {w}");
            }

            ScanAvailableManifests();
            MessageBox.Show(
                $"Đã sao lưu thành công {manifest.TotalFiles:N0} tệp ({BackupSourceItem.FormatBytes(manifest.TotalBytes)})!\nMã gói: {manifest.BackupId}",
                "Sao lưu hoàn tất",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Đã hủy tiến trình sao lưu.";
            AppendLog("Người dùng đã hủy tiến trình sao lưu.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi sao lưu: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi sao lưu", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void BrowseManifest()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Chọn file backup_manifest.json để khôi phục dữ liệu",
            Filter = "Backup Manifest|backup_manifest.json|JSON|*.json"
        };
        if (dlg.ShowDialog() == true)
        {
            SelectedManifestPath = dlg.FileName;
        }
    }

    private async Task RestoreBackupAsync()
    {
        if (!File.Exists(SelectedManifestPath)) return;

        var confirm = MessageBox.Show(
            $"Khôi phục dữ liệu từ:\n{SelectedManifestPath}\nvề thư mục người dùng hiện tại ({Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)})?",
            "Xác nhận khôi phục dữ liệu",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        _cts = new CancellationTokenSource();
        ProgressPercent = 0;

        try
        {
            AppendLog($"Bắt đầu khôi phục dữ liệu từ {SelectedManifestPath}...");
            var prog = new Progress<BackupProgress>(p =>
            {
                ProgressPercent = p.Percentage;
                StatusMessage = p.StatusMessage;
            });

            var (restored, failed, logs) = await _backupService.RestoreBackupAsync(
                SelectedManifestPath,
                targetUserProfileRoot: null,
                VerifySha256,
                prog,
                _cts.Token);

            foreach (var l in logs.Take(15)) AppendLog($"  {l}");
            AppendLog($"KHÔI PHỤC HOÀN TẤT: Thành công {restored:N0} tệp, lỗi {failed} tệp.");
            StatusMessage = $"Khôi phục hoàn tất ({restored:N0} tệp thành công, {failed} lỗi).";
            ProgressPercent = 100;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi khôi phục: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi khôi phục", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void AppendLog(string msg)
    {
        _logBuilder.AppendLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
        OnPropertyChanged(nameof(LogOutput));
    }
}
