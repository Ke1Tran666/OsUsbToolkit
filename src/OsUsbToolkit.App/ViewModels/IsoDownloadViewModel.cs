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

public class IsoDownloadViewModel : ObservableObject
{
    private readonly IsoDownloadService _downloadService = new();
    private readonly List<IsoDownloadCatalogItem> _allItems = new();
    private CancellationTokenSource? _cts;

    public Action? OnIsoDownloadedToUsb { get; set; }

    public ObservableCollection<IsoDownloadCatalogItem> FilteredCatalog { get; } = new();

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

    private IsoDownloadCatalogItem? _selectedCatalogItem;
    public IsoDownloadCatalogItem? SelectedCatalogItem
    {
        get => _selectedCatalogItem;
        set => SetProperty(ref _selectedCatalogItem, value);
    }

    private string _targetUsbRoot = string.Empty;
    public string TargetUsbRoot
    {
        get => _targetUsbRoot;
        set => SetProperty(ref _targetUsbRoot, value);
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

    private readonly StringBuilder _logBuilder = new();
    public string LogOutput => _logBuilder.ToString();

    public ICommand BrowseTargetRootCommand { get; }
    public ICommand DownloadSelectedCatalogCommand { get; }
    public ICommand OpenOfficialPageCommand { get; }
    public ICommand DownloadCustomUrlCommand { get; }
    public ICommand CancelDownloadCommand { get; }

    public IsoDownloadViewModel()
    {
        BrowseTargetRootCommand = new RelayCommand(_ => BrowseTargetRoot());
        DownloadSelectedCatalogCommand = new AsyncRelayCommand(DownloadSelectedAsync, () => SelectedCatalogItem != null);
        OpenOfficialPageCommand = new RelayCommand(_ => OpenOfficialPage(), _ => SelectedCatalogItem != null && !string.IsNullOrWhiteSpace(SelectedCatalogItem.OfficialPageUrl));
        DownloadCustomUrlCommand = new AsyncRelayCommand(DownloadCustomUrlAsync, () => !string.IsNullOrWhiteSpace(CustomDownloadUrl));
        CancelDownloadCommand = new RelayCommand(_ => _cts?.Cancel(), _ => _cts != null);

        var detectedUsb = ToolkitPathResolver.FindToolkitUsbRoot();
        if (!string.IsNullOrEmpty(detectedUsb))
        {
            TargetUsbRoot = detectedUsb;
        }

        LoadCatalog();
    }

    private void LoadCatalog()
    {
        _allItems.Clear();
        _allItems.AddRange(_downloadService.LoadCatalog());
        ApplyFilter();
        AppendLog($"Đã nạp danh mục {_allItems.Count} nguồn tải ISO chính hãng (Windows, Ubuntu, Linux Mint, Fedora, Debian, Hiren's PE).");
    }

    private void ApplyFilter()
    {
        FilteredCatalog.Clear();
        var filtered = SelectedCategoryFilter == "Tất cả"
            ? _allItems
            : _allItems.Where(i => i.Category.ToString().Equals(SelectedCategoryFilter, StringComparison.OrdinalIgnoreCase));

        foreach (var item in filtered) FilteredCatalog.Add(item);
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
        }
    }

    private void OpenOfficialPage()
    {
        if (SelectedCatalogItem == null || string.IsNullOrWhiteSpace(SelectedCatalogItem.OfficialPageUrl)) return;
        OpenUrlInBrowser(SelectedCatalogItem.OfficialPageUrl);
    }

    private async Task DownloadSelectedAsync()
    {
        if (SelectedCatalogItem == null) return;

        // Microsoft web portal items open official browser page + show clear 2-step guide
        if (SelectedCatalogItem.DownloadKind == IsoDownloadKind.MicrosoftPortal)
        {
            OpenUrlInBrowser(SelectedCatalogItem.OfficialPageUrl);
            AppendLog($"Đã mở trang tải chính chủ Microsoft: {SelectedCatalogItem.OfficialPageUrl}");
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

        _cts = new CancellationTokenSource();
        CommandManager.InvalidateRequerySuggested();
        ProgressPercent = 0;

        try
        {
            AppendLog($"Bắt đầu tải chính hãng: {SelectedCatalogItem.Name} -> {TargetUsbRoot}");
            var prog = new Progress<IsoDownloadProgress>(p =>
            {
                ProgressPercent = p.Percentage;
                StatusMessage = p.StatusMessage;
            });

            var result = await _downloadService.DownloadCatalogItemToUsbAsync(
                SelectedCatalogItem,
                TargetUsbRoot,
                VerifyOfficialSha256,
                autoUpdateVentoyConfig: true,
                prog,
                _cts.Token);

            HandleDownloadResult(result, SelectedCatalogItem.DownloadKind == IsoDownloadKind.MicrosoftTool);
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
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task DownloadCustomUrlAsync()
    {
        if (string.IsNullOrWhiteSpace(CustomDownloadUrl)) return;
        if (!EnsureTargetFolderSelected()) return;

        _cts = new CancellationTokenSource();
        CommandManager.InvalidateRequerySuggested();
        ProgressPercent = 0;

        try
        {
            AppendLog($"Bắt đầu tải từ URL trực tiếp [{CustomCategory}]: {CustomDownloadUrl}");
            var prog = new Progress<IsoDownloadProgress>(p =>
            {
                ProgressPercent = p.Percentage;
                StatusMessage = p.StatusMessage;
            });

            var result = await _downloadService.DownloadDirectUrlToUsbAsync(
                CustomDownloadUrl.Trim(),
                TargetUsbRoot,
                CustomCategory,
                string.IsNullOrWhiteSpace(CustomFileName) ? null : CustomFileName.Trim(),
                expectedSha256: null,
                verifyChecksum: false,
                autoUpdateVentoyConfig: true,
                isExternalTool: false,
                prog,
                _cts.Token);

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
            CommandManager.InvalidateRequerySuggested();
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

            if (isMicrosoftTool && File.Exists(result.SavedFilePath))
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
        _logBuilder.AppendLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
        OnPropertyChanged(nameof(LogOutput));
    }
}
