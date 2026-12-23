using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

public class DriverManagerService
{
    private static readonly Lazy<HttpClient> SharedProbeHttpClient = new(() => new HttpClient(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20)
    })
    {
        Timeout = TimeSpan.FromSeconds(4)
    });

    public Task<List<DriverDeviceInfo>> ScanProblemDevicesAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var list = new List<DriverDeviceInfo>();
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "SELECT Name, PNPClass, PNPDeviceID, Manufacturer, ConfigManagerErrorCode, Status FROM Win32_PnPEntity WHERE ConfigManagerErrorCode != 0");
                using var results = searcher.Get();
                foreach (ManagementBaseObject obj in results)
                {
                    using (obj)
                    {
                        ct.ThrowIfCancellationRequested();
                        list.Add(new DriverDeviceInfo
                        {
                            Name = obj["Name"]?.ToString()?.Trim() ?? "Thiết bị chưa xác định",
                            DeviceClass = obj["PNPClass"]?.ToString()?.Trim() ?? "Unknown",
                            PnpDeviceId = obj["PNPDeviceID"]?.ToString()?.Trim() ?? "",
                            Manufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown",
                            ConfigManagerErrorCode = Convert.ToUInt32(obj["ConfigManagerErrorCode"] ?? 0),
                            Status = obj["Status"]?.ToString()?.Trim() ?? "Error"
                        });
                    }
                }
            }
            catch
            {
                // Ignore if WMI unavailable
            }
            return list;
        }, ct);
    }

    public async Task<bool> CheckInternetConnectivityAsync(CancellationToken ct = default)
    {
        if (!NetworkInterface.GetIsNetworkAvailable()) return false;

        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync("8.8.8.8", 2500);
            if (reply.Status == IPStatus.Success) return true;
        }
        catch
        {
            // Fallback to HTTP check
        }

        try
        {
            using var resp = await SharedProbeHttpClient.Value.GetAsync("http://www.msftconnecttest.com/connecttest.txt", HttpCompletionOption.ResponseHeadersRead, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(int InstalledCount, string LogOutput)> InstallOfflineDriversAsync(
        string offlineDriversFolder,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(offlineDriversFolder))
        {
            log?.Report($"Thư mục driver offline chưa tồn tại: {offlineDriversFolder}");
            return (0, "");
        }

        var infFiles = Directory.GetFiles(offlineDriversFolder, "*.inf", SearchOption.AllDirectories);
        if (infFiles.Length == 0)
        {
            log?.Report($"Chưa có file .inf nào trong {offlineDriversFolder}.");
            return (0, "");
        }

        log?.Report($"Tìm thấy {infFiles.Length} gói driver (.inf). Đang cài đặt bằng pnputil...");

        var psi = new ProcessStartInfo
        {
            FileName = "pnputil.exe",
            Arguments = $"/add-driver \"{Path.Combine(offlineDriversFolder, "*.inf")}\" /subdirs /install",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi);
        if (process == null) return (0, "Không thể chạy pnputil.exe");

        var output = await process.StandardOutput.ReadToEndAsync(ct);
        var error = await process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);

        var combined = (output + Environment.NewLine + error).Trim();
        int installedCount = output.Split('\n').Count(line =>
            line.Contains("Added driver", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Driver package installed", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Published Name", StringComparison.OrdinalIgnoreCase));

        log?.Report($"pnputil hoàn tất (mã thoát {process.ExitCode}). Số gói xử lý: {installedCount}.");
        return (installedCount, combined);
    }

    public Task<(int InstalledCount, bool RebootRequired)> InstallWindowsUpdateDriversAsync(
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            int installed = 0;
            bool rebootRequired = false;

            var sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
            if (sessionType == null)
            {
                log?.Report("Không thể khởi tạo Windows Update API (Microsoft.Update.Session).");
                return (0, false);
            }

            dynamic? session = null;
            try
            {
                session = Activator.CreateInstance(sessionType);
                if (session == null) return (0, false);

                log?.Report("Đang tìm kiếm driver mới nhất qua Windows Update API...");
                dynamic searcher = session.CreateUpdateSearcher();
                dynamic searchResult = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");

                int count = (int)searchResult.Updates.Count;
                if (count == 0)
                {
                    log?.Report("Windows Update: Tất cả driver chính hãng đều đã đầy đủ.");
                    return (0, false);
                }

                log?.Report($"Tìm thấy {count} gói driver từ Windows Update. Đang chuẩn bị tải xuống...");

                var collType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
                if (collType == null) return (0, false);
                dynamic updatesToDownload = Activator.CreateInstance(collType)!;

                for (int i = 0; i < count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    dynamic update = searchResult.Updates.Item(i);
                    string title = update.Title?.ToString() ?? $"Driver #{i + 1}";
                    log?.Report($"  + {title}");
                    if (!update.EulaAccepted)
                    {
                        update.AcceptEula();
                    }
                    updatesToDownload.Add(update);
                }

                log?.Report("Đang tải xuống các gói driver...");
                dynamic downloader = session.CreateUpdateDownloader();
                downloader.Updates = updatesToDownload;
                downloader.Download();

                dynamic updatesToInstall = Activator.CreateInstance(collType)!;
                for (int i = 0; i < count; i++)
                {
                    dynamic update = searchResult.Updates.Item(i);
                    if (update.IsDownloaded)
                    {
                        updatesToInstall.Add(update);
                    }
                }

                if ((int)updatesToInstall.Count == 0)
                {
                    log?.Report("Không có gói driver nào tải xuống thành công.");
                    return (0, false);
                }

                log?.Report($"Đang cài đặt {(int)updatesToInstall.Count} gói driver...");
                dynamic installer = session.CreateUpdateInstaller();
                installer.Updates = updatesToInstall;
                dynamic installResult = installer.Install();

                installed = (int)updatesToInstall.Count;
                rebootRequired = (bool)installResult.RebootRequired;
                log?.Report($"Windows Update cài đặt xong {installed} driver. Cần khởi động lại: {(rebootRequired ? "Có" : "Không")}.");
            }
            catch (COMException comEx)
            {
                log?.Report($"Lỗi Windows Update COM (0x{comEx.HResult:X8}): {comEx.Message}. Đảm bảo chạy với quyền Administrator và dịch vụ Windows Update đang bật.");
            }
            catch (Exception ex)
            {
                log?.Report($"Lỗi khi tải driver Windows Update: {ex.Message}");
            }
            finally
            {
                if (session != null && Marshal.IsComObject(session))
                {
                    Marshal.ReleaseComObject(session);
                }
            }

            return (installed, rebootRequired);
        }, ct);
    }

    public async Task<DriverInstallSummary> RunHybridAutoDriverInstallAsync(
        string? offlineDriversRoot = null,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        var summary = new DriverInstallSummary();
        void Emit(string msg)
        {
            summary.Logs.Add(msg);
            log?.Report(msg);
        }

        offlineDriversRoot ??= ToolkitPathResolver.GetOfflineDriversDir();

        // Step 1: Check internet; if offline, install offline network drivers first
        Emit("[Bước 1/3] Kiểm tra kết nối Internet...");
        summary.InternetAvailable = await CheckInternetConnectivityAsync(ct);

        if (!summary.InternetAvailable)
        {
            Emit("Máy chưa có mạng -> Đang cài đặt driver mạng offline dự phòng từ USB...");
            var netDir = Path.Combine(offlineDriversRoot, "network");
            var (netCount, _) = await InstallOfflineDriversAsync(netDir, log, ct);
            summary.OfflineDriversInstalled += netCount;

            if (netCount > 0)
            {
                Emit("Đợi 5 giây để Windows nhận card mạng...");
                await Task.Delay(5000, ct);
                summary.InternetAvailable = await CheckInternetConnectivityAsync(ct);
            }
        }
        else
        {
            Emit("Đã có kết nối Internet.");
        }

        // Step 2: Install remaining offline drivers if user placed any in drivers_offline
        if (Directory.Exists(offlineDriversRoot))
        {
            var allInf = Directory.GetFiles(offlineDriversRoot, "*.inf", SearchOption.AllDirectories);
            if (allInf.Length > 0)
            {
                Emit($"[Bước 2/3] Cài đặt bổ sung {allInf.Length} gói driver offline trên USB...");
                var (offCount, _) = await InstallOfflineDriversAsync(offlineDriversRoot, log, ct);
                summary.OfflineDriversInstalled += offCount;
            }
        }

        // Step 3: Online Windows Update Driver installation
        if (summary.InternetAvailable)
        {
            Emit("[Bước 3/3] Tự động tải & cài driver đầy đủ qua Windows Update...");
            var (wuCount, reboot) = await InstallWindowsUpdateDriversAsync(log, ct);
            summary.WindowsUpdateDriversInstalled = wuCount;
            summary.RebootRequired = reboot;
        }
        else
        {
            Emit("[Cảnh báo] Vẫn chưa có kết nối Internet. Hãy cắm dây LAN hoặc chép driver Wi-Fi (.inf) vào thư mục OSUSB_Tools\\drivers_offline\\network\\.");
        }

        // Optional: Check for Snappy Driver Installer Origin (SDIO) in drivers_offline\sdio
        var sdioDir = Path.Combine(offlineDriversRoot, "sdio");
        if (Directory.Exists(sdioDir))
        {
            var sdioExe = Directory.GetFiles(sdioDir, "SDIO*_x64*.exe").FirstOrDefault()
                       ?? Directory.GetFiles(sdioDir, "SDIO*.exe").FirstOrDefault();
            if (!string.IsNullOrEmpty(sdioExe))
            {
                Emit($"Phát hiện Snappy Driver Installer Origin ({Path.GetFileName(sdioExe)}). Đang chạy chế độ tự động...");
                var psi = new ProcessStartInfo
                {
                    FileName = sdioExe,
                    Arguments = "-autoinstall -nologfile -autoclose",
                    WorkingDirectory = sdioDir,
                    UseShellExecute = false
                };
                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    await proc.WaitForExitAsync(ct);
                    summary.SdioExecuted = true;
                    Emit("SDIO đã hoàn tất.");
                }
            }
        }

        Emit("Hoàn tất quy trình tự động cài đặt Driver!");
        return summary;
    }
}
