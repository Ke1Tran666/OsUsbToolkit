using System.Text;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var scanner = new HardwareScannerService();
var compatibility = new CompatibilityService();
var backupService = new BackupService();
var isoService = new IsoManagerService();

// Non-interactive CLI mode for scripting / smoke verification
if (args.Contains("--check", StringComparer.OrdinalIgnoreCase))
{
    await RunHardwareCheckAsync();
    return;
}

while (true)
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine("==================================================================");
    Console.WriteLine("       OS USB TOOLKIT - WINPE / PRE-OS RESCUE HELPER (v1.0)       ");
    Console.WriteLine("==================================================================");
    Console.ResetColor();

    var usbRoot = ToolkitPathResolver.FindToolkitUsbRoot();
    Console.WriteLine($"USB Toolkit phát hiện: {(usbRoot ?? "Chưa tìm thấy (chạy độc lập)")}");
    Console.WriteLine();
    Console.WriteLine("  [1] Kiểm tra cấu hình máy & Gợi ý hệ điều hành phù hợp");
    Console.WriteLine("  [2] Cứu & Sao lưu dữ liệu người dùng từ ổ cứng sang USB / ổ khác");
    Console.WriteLine("  [3] Xem danh sách file ISO hiện có trên USB");
    Console.WriteLine("  [4] Khôi phục dữ liệu từ file backup_manifest.json");
    Console.WriteLine("  [0] Thoát");
    Console.Write("\nChọn chức năng (0-4): ");

    var choice = Console.ReadLine()?.Trim();
    Console.WriteLine();

    switch (choice)
    {
        case "1":
            await RunHardwareCheckAsync();
            Pause();
            break;
        case "2":
            await RunRescueBackupAsync(usbRoot);
            Pause();
            break;
        case "3":
            ShowIsoList(usbRoot);
            Pause();
            break;
        case "4":
            await RunRestoreAsync();
            Pause();
            break;
        case "0":
            return;
        default:
            Console.WriteLine("Lựa chọn không hợp lệ.");
            break;
    }
}

async Task RunHardwareCheckAsync()
{
    Console.WriteLine("Đang quét thông số phần cứng...");
    var hw = await scanner.ScanAsync();
    var results = compatibility.EvaluateAll(hw);

    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("\n--- THÔNG SỐ PHẦN CỨNG ---");
    Console.ResetColor();
    Console.WriteLine($"  Máy tính   : {hw.MachineName}");
    Console.WriteLine($"  CPU        : {hw.CpuName} ({hw.CpuCores} nhân / {hw.CpuLogicalProcessors} luồng, {hw.CpuMaxClockMhz} MHz)");
    Console.WriteLine($"  RAM        : {hw.TotalRamGb:F1} GB (khả dụng: {hw.AvailableRamGb:F1} GB)");
    Console.WriteLine($"  GPU        : {hw.GpuSummary}");
    Console.WriteLine($"  Firmware   : {hw.FirmwareMode} | TPM: {hw.TpmVersion} | Secure Boot: {(hw.SecureBootEnabled == true ? "Bật" : (hw.SecureBootEnabled == false ? "Tắt" : "N/A"))}");
    foreach (var disk in hw.Disks)
    {
        Console.WriteLine($"  Ổ đĩa      : {disk.Summary}");
    }

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine("\n--- ĐÁNH GIÁ TƯƠNG THÍCH HỆ ĐIỀU HÀNH ---");
    Console.ResetColor();
    foreach (var r in results)
    {
        Console.WriteLine($"  [{r.Score,3}/100] {r.Profile.Name,-42} => {r.VerdictLabel}");
        if (r.Recommendations.Count > 0)
        {
            Console.WriteLine($"            Lưu ý: {r.RecommendationsText}");
        }
    }
}

async Task RunRescueBackupAsync(string? usbRoot)
{
    var profiles = backupService.DiscoverOfflineWindowsUserProfiles();
    if (profiles.Count == 0)
    {
        Console.WriteLine("Không tìm thấy thư mục người dùng (C:\\Users\\*) trên các ổ đĩa cố định.");
        return;
    }

    Console.WriteLine("Các hồ sơ người dùng tìm thấy trên máy:");
    for (int i = 0; i < profiles.Count; i++)
    {
        Console.WriteLine($"  [{i + 1}] {profiles[i]}");
    }

    Console.Write($"Chọn số thứ tự user cần cứu dữ liệu (1-{profiles.Count}): ");
    if (!int.TryParse(Console.ReadLine(), out int idx) || idx < 1 || idx > profiles.Count)
    {
        Console.WriteLine("Hủy thao tác.");
        return;
    }

    var selectedProfile = profiles[idx - 1];
    var sources = backupService.DiscoverUserDataSources(selectedProfile);
    if (sources.Count == 0)
    {
        Console.WriteLine("Không tìm thấy dữ liệu trong user đã chọn.");
        return;
    }

    Console.WriteLine($"\nTìm thấy {sources.Count} mục dữ liệu trong {selectedProfile}:");
    foreach (var s in sources)
    {
        s.IsSelected = true;
        Console.WriteLine($"  + {s.Name,-28} ({s.SizeFormatted}, {s.EstimatedFiles} tệp)");
    }

    var defaultDest = usbRoot != null ? Path.Combine(usbRoot, "Backups") : @"D:\OsUsbBackups";
    Console.Write($"\nNhập thư mục đích lưu sao lưu [Mặc định: {defaultDest}]: ");
    var inputDest = Console.ReadLine()?.Trim();
    var dest = string.IsNullOrWhiteSpace(inputDest) ? defaultDest : inputDest;

    var progress = new Progress<BackupProgress>(p =>
    {
        Console.Write($"\r  Tiến độ: {p.Percentage,5:F1}% ({p.ProcessedFiles}/{p.TotalFiles} tệp)   ");
    });

    try
    {
        var manifest = await backupService.CreateBackupAsync(
            sources,
            dest,
            includeWifiProfiles: false,
            includeExportedDrivers: false,
            computeSha256: true,
            progress);

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"\n\n[HOÀN TẤT] Đã sao lưu {manifest.TotalFiles} tệp ({BackupSourceItem.FormatBytes(manifest.TotalBytes)}) vào {dest}\\{manifest.BackupId}");
        Console.ResetColor();
    }
    catch (Exception ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"\n[LỖI] {ex.Message}");
        Console.ResetColor();
    }
}

void ShowIsoList(string? usbRoot)
{
    if (string.IsNullOrEmpty(usbRoot))
    {
        Console.WriteLine("Không tìm thấy phân vùng USB Toolkit.");
        return;
    }

    var isos = isoService.ScanIsos(usbRoot);
    Console.WriteLine($"Tìm thấy {isos.Count} file ISO trên {usbRoot}:");
    foreach (var iso in isos)
    {
        Console.WriteLine($"  - [{iso.Category}] {iso.FileName} ({iso.SizeFormatted}) -> {iso.RelativeVentoyPath}");
    }
}

async Task RunRestoreAsync()
{
    Console.Write("Nhập đường dẫn đầy đủ đến file backup_manifest.json: ");
    var manifestPath = Console.ReadLine()?.Trim().Trim('"');
    if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
    {
        Console.WriteLine("Không tìm thấy file manifest.");
        return;
    }

    var progress = new Progress<BackupProgress>(p =>
    {
        Console.Write($"\r  Đang khôi phục: {p.Percentage,5:F1}% ({p.ProcessedFiles}/{p.TotalFiles})   ");
    });

    var (restored, failed, _) = await backupService.RestoreBackupAsync(manifestPath, null, verifySha256: true, progress);
    Console.WriteLine($"\nHoàn tất khôi phục: {restored} thành công, {failed} lỗi.");
}

static void Pause()
{
    Console.WriteLine("\nNhấn phím bất kỳ để quay lại menu...");
    Console.ReadKey(true);
    Console.WriteLine();
}
