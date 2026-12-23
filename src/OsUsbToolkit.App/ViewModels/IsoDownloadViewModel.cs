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

public class IsoCatalogRow : ObservableObject
{
    public IsoDownloadCatalogItem Item { get; }

    private LocalIsoMatch _localMatch = new() { Status = LocalIsoStatus.NotChecked };
    public LocalIsoMatch LocalMatch
    {
        get => _localMatch;
        private set => SetProperty(ref _localMatch, value);
    }

    private string _statusKind = "NotChecked"; // Exists, Partial, NotFound, NotChecked
    public string StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    private string _localStatusText = "Chưa chọn USB";
    public string LocalStatusText
    {
        get => _localStatusText;
        private set => SetProperty(ref _localStatusText, value);
    }

    private string _localStatusTooltip = "Chọn ổ USB hoặc thư mục đích để kiểm tra ISO đã có sẵn.";
    public string LocalStatusTooltip
    {
        get => _localStatusTooltip;
        private set => SetProperty(ref _localStatusTooltip, value);
    }

    public bool ExistsLocally => LocalMatch.Exists;
    public bool IsPartialDownload => LocalMatch.IsPartial;

    public IsoCatalogRow(IsoDownloadCatalogItem item)
    {
        Item = item;
    }

    public void ApplyLocalMatch(LocalIsoMatch match)
    {
        LocalMatch = match;
        switch (match.Status)
        {
            case LocalIsoStatus.Exists:
                StatusKind = "Exists";
                LocalStatusText = $"Đã có sẵn ({match.SizeDisplay})";
                LocalStatusTooltip = $"File đã tồn tại: {match.FileName}\nĐường dẫn: {match.FilePath}\nDung lượng: {match.SizeDisplay}";
                break;
            case LocalIsoStatus.PartialDownload:
                StatusKind = "Partial";
                LocalStatusText = $"Tải dở ({match.SizeDisplay})";
                LocalStatusTooltip = $"File đang tải dở: {match.FileName}\nĐường dẫn: {match.FilePath}\nBấm tải để tiếp tục (Resume).";
                break;
            case LocalIsoStatus.NotFound:
                StatusKind = "NotFound";
                LocalStatusText = "Chưa tải";
                LocalStatusTooltip = "Chưa phát hiện file ISO tương ứng trong USB / thư mục đích.";
                break;
            default:
                StatusKind = "NotChecked";
                LocalStatusText = "Chưa chọn USB";
                LocalStatusTooltip = "Chọn ổ USB hoặc thư mục đích để kiểm tra ISO đã có sẵn.";
                break;
        }
        OnPropertyChanged(nameof(ExistsLocally));
        OnPropertyChanged(nameof(IsPartialDownload));
    }
}

public class IsoDownloadViewModel : ObservableObject
{
    private readonly IsoDownloadService _downloadService = new();
    private readonly List<IsoCatalogRow> _allRows = new();
    private CancellationTokenSource? _cts;

    public Action? OnIsoDownloadedToUsb { get; set; }

    public ObservableCollection<IsoCatalogRow> FilteredCatalog { get; } = new();

    public string[] CategoryFilters { get; } = { "Tất cả", "Windows", "Linux", "Rescue" };
    public OsCategory[] CustomCategories { get; } = { OsCategory.Windows, OsCategory.Linux, OsCategory.Rescue };

    private string _selectedCategoryFilter = "Tất cả";
    public string SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (SetProperty(ref _selectedCategoryFilter, value))
            {
                ApplyFilter();
            }
        }
    }

    private IsoCatalogRow? _selectedCatalogItem;
    public IsoCatalogRow? SelectedCatalogItem
    {
        get => _selectedCatalogItem;
        set
        {
            if (SetProperty(ref _selectedCatalogItem, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    private string _targetUsbRoot = string.Empty;
    public string TargetUsbRoot
    {
        get => _targetUsbRoot;
        set
        {
            if (SetProperty(ref _targetUsbRoot, value))
            {
                RefreshLocalIsoStatus(logResult: false);
            }
        }
    }

    private string _customDownloadUrl = string.Empty;
    public string CustomDownloadUrl
    {
        get => _customDownloadUrl;
        set => SetProperty(ref _customDownloadUrl, value);
    }

    private string _customFileName = string.Empty;
    public string CustomFileName
    {
        get => _customFileName;
        set => SetProperty(ref _customFileName, value);
    }

    private OsCategory _customCategory = OsCategory.Windows;
    public OsCategory CustomCategory
    {
        get => _customCategory;
        set => SetProperty(ref _customCategory, value);
    }

    private bool _verifyOfficialSha256 = true;
    public bool VerifyOfficialSha256
    {
        get => _verifyOfficialSha256;
        set => SetProperty(ref _verifyOfficialSha256, value);
    }

    private double _progressPercent;
    public double ProgressPercent
    {
        get => _progressPercent;
        set => SetProperty(ref _progressPercent, value);
    }

    private string _statusMessage = "Chọn hệ điều hành trong danh mục chính hãng bên dưới hoặc dán link tải trực tiếp từ Microsoft.";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private readonly BoundedLogBuffer _logBuffer = new(200);
    public string LogOutput => _logBuffer.Text;

    public ICommand BrowseTargetRootCommand { get; }
    public ICommand RefreshLocalStatusCommand { get; }
    public ICommand OpenExistingFileFolderCommand { get; }
    public ICommand DownloadSelectedCatalogCommand { get; }
    public ICommand OpenOfficialPageCommand { get; }
    public ICommand DownloadCustomUrlCommand { get; }
    public ICommand CancelDownloadCommand { get; }

    public IsoDownloadViewModel()
    {
        BrowseTargetRootCommand = new RelayCommand(_ => BrowseTargetRoot());
        RefreshLocalStatusCommand = new RelayCommand(_ => RefreshLocalIsoStatus(logResult: true));
        OpenExistingFileFolderCommand = new RelayCommand(
            _ => OpenExistingFileLocation(),
            _ => SelectedCatalogItem != null &&
                 (SelectedCatalogItem.ExistsLocally || SelectedCatalogItem.IsPartialDownload) &&
                 File.Exists(SelectedCatalogItem.LocalMatch.FilePath));
        DownloadSelectedCatalogCommand = new AsyncRelayCommand(DownloadSelectedAsync, () => SelectedCatalogItem != null);
        OpenOfficialPageCommand = new RelayCommand(_ => OpenOfficialPage(), _ => SelectedCatalogItem != null && !string.IsNullOrWhiteSpace(SelectedCatalogItem.Item.OfficialPageUrl));
        DownloadCustomUrlCommand = new AsyncRelayCommand(DownloadCustomUrlAsync, () => !string.IsNullOrWhiteSpace(CustomDownloadUrl));
        CancelDownloadCommand = new RelayCommand(_ => _cts?.Cancel(), _ => _cts != null);

        LoadCatalog();

        var detectedUsb = ToolkitPathResolver.FindToolkitUsbRoot();
        if (!string.IsNullOrEmpty(detectedUsb))
        {
            TargetUsbRoot = detectedUsb;
        }
        else
        {
            RefreshLocalIsoStatus(logResult: false);
        }
    }

    private void LoadCatalog()
    {
        _allRows.Clear();
        foreach (var item in _downloadService.LoadCatalog())
        {
            _allRows.Add(new IsoCatalogRow(item));
        }
        ApplyFilter();
        AppendLog($"Đã nạp danh mục {_allRows.Count} nguồn tải ISO chính hãng (Windows, Ubuntu, Linux Mint, Fedora, Debian, Hiren's PE).");
    }

    public void RefreshLocalIsoStatus(bool logResult = false)
    {
        if (_allRows.Count == 0) return;

        var matches = _downloadService.DetectExistingCatalogFiles(_allRows.Select(r => r.Item), TargetUsbRoot);
        int existingCount = 0;
        int partialCount = 0;

        foreach (var row in _allRows)
        {
            if (matches.TryGetValue(row.Item.Id, out var match))
            {
                row.ApplyLocalMatch(match);
                if (match.Exists) existingCount++;
                else if (match.IsPartial) partialCount++;
            }
        }

        CommandManager.InvalidateRequerySuggested();

        if (!string.IsNullOrWhiteSpace(TargetUsbRoot) && Directory.Exists(TargetUsbRoot))
        {
            var summary = partialCount > 0
                ? $"Kiểm tra thư mục đích ({TargetUsbRoot}): Đã có sẵn {existingCount}/{_allRows.Count} ISO • Đang tải dở: {partialCount}."
                : $"Kiểm tra thư mục đích ({TargetUsbRoot}): Đã có sẵn {existingCount}/{_allRows.Count} ISO.";
            if (logResult)
            {
                StatusMessage = summary;
                AppendLog(summary);
            }
            else if (existingCount > 0)
            {
                StatusMessage = summary;
            }
        }
        else if (logResult)
        {
            StatusMessage = "Chưa chọn ổ USB / thư mục đích hợp lệ để kiểm tra ISO đã có sẵn.";
        }
    }

    private void ApplyFilter()
    {
        FilteredCatalog.Clear();
        var filtered = SelectedCategoryFilter == "Tất cả"
            ? _allRows
            : _allRows.Where(r => r.Item.Category.ToString().Equals(SelectedCategoryFilter, StringComparison.OrdinalIgnoreCase));

        foreach (var row in filtered) FilteredCatalog.Add(row);
        if (FilteredCatalog.Count > 0 && (SelectedCatalogItem == null || !FilteredCatalog.Contains(SelectedCatalogItem)))
        {
            SelectedCatalogItem = FilteredCatalog[0];
        }
    }

    private void BrowseTargetRoot()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Chọn ổ USB đích (hoặc thư mục chứa ISO)"
        };
        if (dlg.ShowDialog() == true)
        {
            TargetUsbRoot = dlg.FolderName;
            RefreshLocalIsoStatus(logResult: true);
        }
    }

    private void OpenExistingFileLocation()
    {
        var path = SelectedCatalogItem?.LocalMatch.FilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // Ignore
        }
    }

    private void OpenOfficialPage()
    {
        if (SelectedCatalogItem == null || string.IsNullOrWhiteSpace(SelectedCatalogItem.Item.OfficialPageUrl)) return;
        OpenUrlInBrowser(SelectedCatalogItem.Item.OfficialPageUrl);
    }

    private async Task DownloadSelectedAsync()
    {
        if (SelectedCatalogItem == null) return;
        var selectedRow = SelectedCatalogItem;
        var item = selectedRow.Item;

        if (!string.IsNullOrWhiteSpace(TargetUsbRoot) && Directory.Exists(TargetUsbRoot))
        {
            RefreshLocalIsoStatus(logResult: false);
        }

        // Microsoft web portal items open official browser page + show clear 2-step guide
        if (item.DownloadKind == IsoDownloadKind.MicrosoftPortal)
        {
            if (selectedRow.ExistsLocally)
            {
                var confirmPortal = MessageBox.Show(
                    $"Bản ISO này đã tồn tại trên USB / thư mục đích:\n\n" +
                    $"• Tên file: {selectedRow.LocalMatch.FileName}\n" +
                    $"• Dung lượng: {selectedRow.LocalMatch.SizeDisplay}\n" +
                    $"• Đường dẫn: {selectedRow.LocalMatch.FilePath}\n\n" +
                    "Bạn vẫn muốn mở trang chủ Microsoft để tải bản mới không?",
                    "ISO đã tồn tại",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    MessageBoxResult.No);

                if (confirmPortal != MessageBoxResult.Yes)
                {
                    StatusMessage = $"Giữ nguyên ISO đã có sẵn: {selectedRow.LocalMatch.FileName} ({selectedRow.LocalMatch.SizeDisplay}).";
                    AppendLog($"Bỏ qua tải mới — ISO đã tồn tại: {selectedRow.LocalMatch.FilePath}");
                    return;
                }
            }

            OpenUrlInBrowser(item.OfficialPageUrl);
            AppendLog($"Đã mở trang tải chính chủ Microsoft: {item.OfficialPageUrl}");
            StatusMessage = "Đã mở trang Microsoft: Chọn phiên bản -> Nhấn Download -> Chuột phải nút tải '64-bit Download' chọn Copy link rồi dán vào ô 'Link ISO trực tiếp' bên dưới!";
            MessageBox.Show(
                "Microsoft cấp link tải Windows 10/11 chính chủ có hiệu lực 24 giờ theo phiên trình duyệt.\n\n" +
                "Cách tải thẳng vào USB:\n" +
                "1. Trên trang Microsoft vừa mở, chọn phiên bản & ngôn ngữ -> bấm Confirm.\n" +
                "2. Chuột phải nút '64-bit Download' -> chọn 'Copy link address'.\n" +
                "3. Dán link đó vào ô 'Tải từ Link ISO trực tiếp' bên dưới và bấm Tải ngay (hỗ trợ tải tiếp khi rớt mạng & tự cập nhật ventoy.json).",
                "Hướng dẫn tải Windows chính chủ vào USB",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (!EnsureTargetFolderSelected()) return;
        RefreshLocalIsoStatus(logResult: false);

        bool overwriteExisting = false;
        if (selectedRow.ExistsLocally)
        {
            var confirmOverwrite = MessageBox.Show(
                $"File ISO này đã tồn tại trên USB / thư mục đích:\n\n" +
                $"• Tên file: {selectedRow.LocalMatch.FileName}\n" +
                $"• Dung lượng: {selectedRow.LocalMatch.SizeDisplay}\n" +
                $"• Đường dẫn: {selectedRow.LocalMatch.FilePath}\n\n" +
                "Bạn có muốn tải lại và ghi đè bản mới không?",
                "ISO đã tồn tại",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);

            if (confirmOverwrite != MessageBoxResult.Yes)
            {
                StatusMessage = $"Giữ nguyên ISO đã có sẵn: {selectedRow.LocalMatch.FileName} ({selectedRow.LocalMatch.SizeDisplay}).";
                AppendLog($"Bỏ qua tải lại — giữ nguyên file hiện có: {selectedRow.LocalMatch.FilePath}");
                return;
            }

            overwriteExisting = true;
        }

        _cts = new CancellationTokenSource();
        CommandManager.InvalidateRequerySuggested();
        ProgressPercent = 0;

        try
        {
            AppendLog($"Bắt đầu tải chính hãng: {item.Name} -> {TargetUsbRoot}");
            var prog = new Progress<IsoDownloadProgress>(p =>
            {
                ProgressPercent = p.Percentage;
                StatusMessage = p.StatusMessage;
            });

            var result = await _downloadService.DownloadCatalogItemToUsbAsync(
                item,
                TargetUsbRoot,
                VerifyOfficialSha256,
                autoUpdateVentoyConfig: true,
                prog,
                _cts.Token,
                overwriteExisting);

            HandleDownloadResult(result, item.DownloadKind == IsoDownloadKind.MicrosoftTool);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Đã tạm dừng / hủy tải xuống (phần đã tải .part được giữ lại để tải tiếp lần sau).";
            AppendLog("Đã hủy tải xuống. Bạn có thể bấm Tải lại để tiếp tục (Resume).");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi tải ISO: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi tải ISO", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            RefreshLocalIsoStatus(logResult: false);
            CommandManager.InvalidateRequerySuggested();
            SystemMemoryOptimizer.TrimMemory(compactLoh: true);
        }
    }

    private async Task DownloadCustomUrlAsync()
    {
        if (string.IsNullOrWhiteSpace(CustomDownloadUrl)) return;
        if (!EnsureTargetFolderSelected()) return;

        var trimmedUrl = CustomDownloadUrl.Trim();
        var trimmedFileName = string.IsNullOrWhiteSpace(CustomFileName) ? null : CustomFileName.Trim();

        bool overwriteExisting = false;
        var existingDirect = IsoDownloadService.CheckExistingDirectFile(TargetUsbRoot, CustomCategory, trimmedUrl, trimmedFileName);
        if (existingDirect.Exists)
        {
            var confirmOverwrite = MessageBox.Show(
                $"File ISO đích đã tồn tại trên USB / thư mục đích:\n\n" +
                $"• Tên file: {existingDirect.FileName}\n" +
                $"• Dung lượng: {existingDirect.SizeDisplay}\n" +
                $"• Đường dẫn: {existingDirect.FilePath}\n\n" +
                "Bạn có muốn tải lại và ghi đè file này không?",
                "ISO đã tồn tại",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);

            if (confirmOverwrite != MessageBoxResult.Yes)
            {
                StatusMessage = $"Giữ nguyên ISO đã có sẵn: {existingDirect.FileName} ({existingDirect.SizeDisplay}).";
                AppendLog($"Bỏ qua tải từ URL — file đã tồn tại: {existingDirect.FilePath}");
                return;
            }

            overwriteExisting = true;
        }

        _cts = new CancellationTokenSource();
        CommandManager.InvalidateRequerySuggested();
        ProgressPercent = 0;

        try
        {
            AppendLog($"Bắt đầu tải từ URL trực tiếp [{CustomCategory}]: {trimmedUrl}");
            var prog = new Progress<IsoDownloadProgress>(p =>
            {
                ProgressPercent = p.Percentage;
                StatusMessage = p.StatusMessage;
            });

            var result = await _downloadService.DownloadDirectUrlToUsbAsync(
                trimmedUrl,
                TargetUsbRoot,
                CustomCategory,
                trimmedFileName,
                expectedSha256: null,
                verifyChecksum: false,
                autoUpdateVentoyConfig: true,
                isExternalTool: false,
                prog,
                _cts.Token,
                overwriteExisting);

            HandleDownloadResult(result, isMicrosoftTool: false);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Đã hủy tải từ URL trực tiếp (giữ file .part để tải tiếp).";
            AppendLog("Đã hủy tải URL trực tiếp.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi tải từ URL: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi tải ISO", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            RefreshLocalIsoStatus(logResult: false);
            CommandManager.InvalidateRequerySuggested();
            SystemMemoryOptimizer.TrimMemory(compactLoh: true);
        }
    }

    private void HandleDownloadResult(IsoDownloadResult result, bool isMicrosoftTool)
    {
        if (result.Success)
        {
            ProgressPercent = 100;
            AppendLog($"[THÀNH CÔNG] {result.Message}");
            if (!string.IsNullOrEmpty(result.ActualSha256))
            {
                AppendLog($"  SHA-256: {result.ActualSha256}");
            }

            if (result.AlreadyExisted)
            {
                MessageBox.Show(result.Message, "ISO đã tồn tại", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else if (isMicrosoftTool && File.Exists(result.SavedFilePath))
            {
                var runNow = MessageBox.Show(
                    $"Đã tải xong công cụ chính chủ Microsoft tại:\n{result.SavedFilePath}\n\nBạn có muốn khởi chạy ngay để tạo file ISO Windows lưu vào {Path.Combine(TargetUsbRoot, "ISO", "Windows")} không?",
                    "Tải thành công Microsoft Media Creation Tool",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (runNow == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(result.SavedFilePath) { UseShellExecute = true });
                }
            }
            else
            {
                OnIsoDownloadedToUsb?.Invoke();
                MessageBox.Show(result.Message, "Tải ISO hoàn tất", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        else
        {
            AppendLog($"[CẢNH BÁO] {result.Message}");
            MessageBox.Show(result.Message, "Cảnh báo kiểm chứng ISO", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool EnsureTargetFolderSelected()
    {
        if (!string.IsNullOrWhiteSpace(TargetUsbRoot) && Directory.Exists(TargetUsbRoot))
        {
            return true;
        }

        MessageBox.Show(
            "Hãy chọn ổ USB đích (hoặc thư mục lưu trữ) trước khi tải file ISO!",
            "Chưa chọn ổ đĩa đích",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        BrowseTargetRoot();
        return !string.IsNullOrWhiteSpace(TargetUsbRoot) && Directory.Exists(TargetUsbRoot);
    }

    private static void OpenUrlInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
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
