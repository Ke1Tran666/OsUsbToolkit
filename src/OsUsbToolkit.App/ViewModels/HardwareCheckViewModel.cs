using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using OsUsbToolkit.App.Infrastructure;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App.ViewModels;

public class HardwareCheckViewModel : ObservableObject
{
    private readonly HardwareScannerService _scanner = new();
    private readonly CompatibilityService _compatibility = new();

    public ObservableCollection<CompatibilityResult> Results { get; } = new();
    public ObservableCollection<CriterionCheck> SelectedProfileChecks { get; } = new();
    public ObservableCollection<DiskInfo> Disks { get; } = new();

    private HardwareReport? _report;
    public HardwareReport? Report
    {
        get => _report;
        set => SetProperty(ref _report, value);
    }

    private CompatibilityResult? _selectedResult;
    public CompatibilityResult? SelectedResult
    {
        get => _selectedResult;
        set
        {
            if (SetProperty(ref _selectedResult, value))
            {
                SelectedProfileChecks.Clear();
                if (value != null)
                {
                    foreach (var c in value.Checks) SelectedProfileChecks.Add(c);
                }
            }
        }
    }

    private string _topRecommendation = "Đang quét cấu hình phần cứng...";
    public string TopRecommendation
    {
        get => _topRecommendation;
        set => SetProperty(ref _topRecommendation, value);
    }

    private string _firmwareSummary = "-";
    public string FirmwareSummary
    {
        get => _firmwareSummary;
        set => SetProperty(ref _firmwareSummary, value);
    }

    private string _storageSummary = "-";
    public string StorageSummary
    {
        get => _storageSummary;
        set => SetProperty(ref _storageSummary, value);
    }

    private bool _isScanning;
    public bool IsScanning
    {
        get => _isScanning;
        set => SetProperty(ref _isScanning, value);
    }

    public ICommand RescanCommand { get; }
    public ICommand RebootToUefiCommand { get; }

    public HardwareCheckViewModel()
    {
        RescanCommand = new AsyncRelayCommand(ScanHardwareAsync);
        RebootToUefiCommand = new RelayCommand(_ => RebootToFirmware());
        _ = ScanHardwareAsync();
    }

    public async Task ScanHardwareAsync()
    {
        IsScanning = true;
        TopRecommendation = "Đang thu thập thông số CPU, RAM, Ổ đĩa, UEFI, TPM và Secure Boot...";

        try
        {
            var hw = await _scanner.ScanAsync();
            Report = hw;

            Disks.Clear();
            foreach (var d in hw.Disks) Disks.Add(d);

            var fwStr = hw.FirmwareMode == FirmwareTypeMode.Uefi ? "UEFI"
                      : hw.FirmwareMode == FirmwareTypeMode.LegacyBios ? "Legacy BIOS" : "Chưa xác định";
            var sbStr = hw.SecureBootEnabled == true ? "Bật" : (hw.SecureBootEnabled == false ? "Tắt" : "N/A");
            FirmwareSummary = $"{fwStr} | TPM: {hw.TpmVersion} | Secure Boot: {sbStr}";

            StorageSummary = hw.Disks.Count > 0
                ? string.Join("  •  ", hw.Disks.Select(d => d.Summary))
                : "Không đọc được danh sách ổ đĩa vật lý";

            var evaluated = _compatibility.EvaluateAll(hw);
            Results.Clear();
            foreach (var r in evaluated) Results.Add(r);

            if (Results.Count > 0)
            {
                SelectedResult = Results[0];
                var best = Results[0];
                TopRecommendation = $"Khuyến nghị tối ưu nhất: {best.Profile.Name} ({best.VerdictLabel} — Điểm {best.Score}/100). {best.RecommendationsText}";
            }
        }
        catch (Exception ex)
        {
            TopRecommendation = $"Lỗi quét phần cứng: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
            SystemMemoryOptimizer.TrimMemory(compactLoh: false);
        }
    }

    private static void RebootToFirmware()
    {
        var confirm = MessageBox.Show(
            "Máy tính sẽ khởi động lại ngay vào màn hình UEFI/BIOS (hoặc Boot Menu) để bạn boot từ USB.\nHãy chắc chắn bạn đã sao lưu dữ liệu và lưu các công việc đang mở!\n\nTiếp tục khởi động lại?",
            "Khởi động lại vào UEFI/BIOS",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/r /fw /t 3")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Không thể gọi lệnh khởi động lại UEFI: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
