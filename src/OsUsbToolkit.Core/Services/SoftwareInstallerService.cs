using System.Diagnostics;
using System.Text.Json;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

public class SoftwareInstallerService
{
    public List<SoftwareItem> LoadCatalog(string? customPath = null)
    {
        var path = customPath ?? ToolkitPathResolver.ResolveAssetPath("apps_catalog.json");
        if (!File.Exists(path)) return new List<SoftwareItem>();

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<List<SoftwareItem>>(json) ?? new List<SoftwareItem>();
    }

    public static string BuildWingetInstallArguments(SoftwareItem item)
    {
        return $"install --id \"{item.WingetId}\" --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity";
    }

    public static string? ResolveOfflineInstallerPath(SoftwareItem item, string offlineAppsDir)
    {
        if (string.IsNullOrWhiteSpace(item.OfflineRelativePath) || string.IsNullOrWhiteSpace(offlineAppsDir))
            return null;

        var direct = Path.Combine(offlineAppsDir, item.OfflineRelativePath);
        if (File.Exists(direct)) return direct;

        var byId = Path.Combine(offlineAppsDir, item.Id, item.OfflineRelativePath);
        if (File.Exists(byId)) return byId;

        return null;
    }

    public async Task<bool> IsWingetAvailableAsync(CancellationToken ct = default)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "winget.exe",
                Arguments = "--version",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            await proc.WaitForExitAsync(ct);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public async Task<List<SoftwareInstallResult>> InstallBatchAsync(
        IEnumerable<SoftwareItem> items,
        SoftwareInstallMode mode,
        string? offlineAppsDir = null,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        var results = new List<SoftwareInstallResult>();
        var list = items.ToList();
        offlineAppsDir ??= ToolkitPathResolver.GetOfflineAppsDir();

        var driverSvc = new DriverManagerService();
        bool hasInternet = mode != SoftwareInstallMode.OfflineOnly && await driverSvc.CheckInternetConnectivityAsync(ct);
        bool hasWinget = hasInternet && await IsWingetAvailableAsync(ct);

        log?.Report($"Bắt đầu cài đặt {list.Count} phần mềm (Chế độ: {mode} | Internet: {(hasInternet ? "Có" : "Không")} | WinGet: {(hasWinget ? "Sẵn sàng" : "Chưa có")})");

        int index = 0;
        foreach (var item in list)
        {
            ct.ThrowIfCancellationRequested();
            index++;
            log?.Report($"[{index}/{list.Count}] Đang xử lý: {item.Name}...");

            var offlinePath = ResolveOfflineInstallerPath(item, offlineAppsDir);
            bool tryOnline = mode == SoftwareInstallMode.OnlineOnly || (mode == SoftwareInstallMode.Hybrid && hasWinget);
            bool tryOffline = mode == SoftwareInstallMode.OfflineOnly || (mode == SoftwareInstallMode.Hybrid && (!hasWinget || !tryOnline));

            SoftwareInstallResult? res = null;

            if (tryOnline && !string.IsNullOrWhiteSpace(item.WingetId))
            {
                res = await InstallViaWingetAsync(item, log, ct);
                if (!res.Success && mode == SoftwareInstallMode.Hybrid && offlinePath != null)
                {
                    log?.Report($"  -> WinGet thất bại, chuyển sang bộ cài Offline trên USB...");
                    res = await InstallViaOfflineFileAsync(item, offlinePath, log, ct);
                }
            }
            else if (tryOffline && offlinePath != null)
            {
                res = await InstallViaOfflineFileAsync(item, offlinePath, log, ct);
            }
            else
            {
                var reason = mode == SoftwareInstallMode.OfflineOnly
                    ? $"Không tìm thấy file cài đặt offline '{item.OfflineRelativePath}' trong {offlineAppsDir}."
                    : (!hasInternet
                        ? $"Không có Internet và chưa có file offline '{item.OfflineRelativePath}'."
                        : "WinGet chưa sẵn sàng và chưa có file offline dự phòng.");
                res = new SoftwareInstallResult
                {
                    Item = item,
                    Success = false,
                    MethodUsed = "Skipped",
                    Message = reason
                };
                log?.Report($"  [BỎ QUA] {item.Name}: {reason}");
            }

            results.Add(res);
        }

        int okCount = results.Count(r => r.Success);
        log?.Report($"Hoàn tất cài phần mềm: Thành công {okCount}/{results.Count}.");
        return results;
    }

    private static async Task<SoftwareInstallResult> InstallViaWingetAsync(SoftwareItem item, IProgress<string>? log, CancellationToken ct)
    {
        try
        {
            var args = BuildWingetInstallArguments(item);
            var psi = new ProcessStartInfo
            {
                FileName = "winget.exe",
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                return new SoftwareInstallResult { Item = item, Success = false, MethodUsed = "WinGet", Message = "Không khởi chạy được winget.exe." };
            }

            var output = await proc.StandardOutput.ReadToEndAsync(ct);
            var error = await proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);

            // Exit code 0 or -1978335189 (already installed / no applicable upgrade)
            bool success = proc.ExitCode == 0 || proc.ExitCode == -1978335189;
            var msg = success
                ? "Cài đặt thành công qua WinGet."
                : $"WinGet mã lỗi {proc.ExitCode}: {(string.IsNullOrWhiteSpace(error) ? output : error).Trim()}";
            if (msg.Length > 240) msg = msg[..240] + "...";

            log?.Report(success ? $"  [OK] {item.Name} (WinGet)" : $"  [LỖI] {item.Name}: {msg}");
            return new SoftwareInstallResult { Item = item, Success = success, MethodUsed = "WinGet", Message = msg };
        }
        catch (Exception ex)
        {
            log?.Report($"  [LỖI] {item.Name}: {ex.Message}");
            return new SoftwareInstallResult { Item = item, Success = false, MethodUsed = "WinGet", Message = ex.Message };
        }
    }

    private static async Task<SoftwareInstallResult> InstallViaOfflineFileAsync(SoftwareItem item, string installerPath, IProgress<string>? log, CancellationToken ct)
    {
        try
        {
            bool isMsi = installerPath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            var psi = new ProcessStartInfo
            {
                FileName = isMsi ? "msiexec.exe" : installerPath,
                Arguments = isMsi ? $"/i \"{installerPath}\" {item.SilentArgs}" : item.SilentArgs,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                return new SoftwareInstallResult { Item = item, Success = false, MethodUsed = "Offline", Message = "Không thể chạy file cài đặt offline." };
            }

            await proc.WaitForExitAsync(ct);
            // 0 = OK, 3010 = Success (reboot required)
            bool success = proc.ExitCode == 0 || proc.ExitCode == 3010;
            var msg = success
                ? $"Cài đặt thành công từ file offline ({Path.GetFileName(installerPath)})."
                : $"Bộ cài offline trả về mã lỗi {proc.ExitCode}.";

            log?.Report(success ? $"  [OK] {item.Name} (Offline)" : $"  [LỖI] {item.Name}: {msg}");
            return new SoftwareInstallResult { Item = item, Success = success, MethodUsed = "Offline", Message = msg };
        }
        catch (Exception ex)
        {
            log?.Report($"  [LỖI] {item.Name}: {ex.Message}");
            return new SoftwareInstallResult { Item = item, Success = false, MethodUsed = "Offline", Message = ex.Message };
        }
    }
}
