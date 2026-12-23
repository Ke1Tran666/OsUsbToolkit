using System.Diagnostics;
using System.Management;
using System.Text;
using System.Text.Json;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

public class UsbDriveService
{
    public List<UsbDriveInfo> GetRemovableUsbDrives()
    {
        var result = new List<UsbDriveInfo>();
        var systemDriveLetter = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

        try
        {
            using var diskSearcher = new ManagementObjectSearcher(
                "SELECT DeviceID, Index, Model, Size, InterfaceType, SerialNumber FROM Win32_DiskDrive WHERE InterfaceType='USB'");
            using var diskResults = diskSearcher.Get();

            foreach (ManagementBaseObject disk in diskResults)
            {
                using (disk)
                {
                    var diskIndex = Convert.ToInt32(disk["Index"] ?? -1);
                    var model = disk["Model"]?.ToString()?.Trim() ?? "USB Storage";
                    var serial = disk["SerialNumber"]?.ToString()?.Trim() ?? "";
                    var diskId = disk["DeviceID"]?.ToString();
                    if (string.IsNullOrEmpty(diskId)) continue;

                    var hasVentoy = false;
                    var logicalLetters = new List<string>();

                    // Walk partitions of this USB physical disk
                    var escapedId = diskId.Replace("\\", "\\\\");
                    using var partSearcher = new ManagementObjectSearcher(
                        $"ASSOCIATORS OF {{Win32_DiskDrive.DeviceID='{escapedId}'}} WHERE AssocClass = Win32_DiskDriveToDiskPartition");
                    using var partResults = partSearcher.Get();

                    foreach (ManagementBaseObject partition in partResults)
                    {
                        using (partition)
                        {
                            var partId = partition["DeviceID"]?.ToString();
                            if (string.IsNullOrEmpty(partId)) continue;

                            using var logicalSearcher = new ManagementObjectSearcher(
                                $"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{partId}'}} WHERE AssocClass = Win32_LogicalDiskToPartition");
                            using var logicalResults = logicalSearcher.Get();

                            foreach (ManagementBaseObject logical in logicalResults)
                            {
                                using (logical)
                                {
                                    var letter = logical["DeviceID"]?.ToString();
                                    var label = logical["VolumeName"]?.ToString() ?? "";
                                    if (label.Equals("VTOYEFI", StringComparison.OrdinalIgnoreCase))
                                    {
                                        hasVentoy = true;
                                        continue;
                                    }
                                    if (!string.IsNullOrEmpty(letter))
                                    {
                                        logicalLetters.Add(letter.EndsWith("\\") ? letter : letter + "\\");
                                    }
                                }
                            }
                        }
                    }

                    // Also detect Ventoy via partition count / EFI label or ventoy folder
                    foreach (var rootPath in logicalLetters)
                    {
                        if (rootPath.Equals(systemDriveLetter, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            var driveInfo = new DriveInfo(rootPath);
                            if (!driveInfo.IsReady) continue;

                            var ventoyFolderExists = Directory.Exists(Path.Combine(rootPath, "ventoy"));
                            var markerExists = File.Exists(Path.Combine(rootPath, ToolkitPathResolver.MarkerRelativePath));

                            result.Add(new UsbDriveInfo
                            {
                                DiskNumber = diskIndex,
                                DriveLetter = rootPath,
                                VolumeLabel = driveInfo.VolumeLabel,
                                Model = model,
                                FileSystem = driveInfo.DriveFormat,
                                TotalBytes = driveInfo.TotalSize,
                                FreeBytes = driveInfo.AvailableFreeSpace,
                                HasVentoy = hasVentoy || ventoyFolderExists,
                                HasToolkitInitialized = markerExists,
                                SerialNumber = serial
                            });
                        }
                        catch
                        {
                            // Ignore unreadable volume
                        }
                    }
                }
            }
        }
        catch
        {
            // Fallback to DriveInfo.DriveType == Removable
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Removable) continue;
                    if (drive.RootDirectory.FullName.Equals(systemDriveLetter, StringComparison.OrdinalIgnoreCase)) continue;

                    result.Add(new UsbDriveInfo
                    {
                        DiskNumber = -1,
                        DriveLetter = drive.RootDirectory.FullName,
                        VolumeLabel = drive.VolumeLabel,
                        Model = "Removable USB",
                        FileSystem = drive.DriveFormat,
                        TotalBytes = drive.TotalSize,
                        FreeBytes = drive.AvailableFreeSpace,
                        HasVentoy = Directory.Exists(Path.Combine(drive.RootDirectory.FullName, "ventoy")),
                        HasToolkitInitialized = File.Exists(Path.Combine(drive.RootDirectory.FullName, ToolkitPathResolver.MarkerRelativePath))
                    });
                }
                catch
                {
                    // Ignore
                }
            }
        }

        return result;
    }

    public Task InitializeUsbStructureAsync(
        string usbRoot,
        bool deployCurrentExecutables = true,
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(usbRoot) || !Directory.Exists(usbRoot))
            {
                throw new DirectoryNotFoundException($"Không tìm thấy ổ đĩa đích: {usbRoot}");
            }

            var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            if (Path.GetFullPath(usbRoot).Equals(Path.GetFullPath(systemRoot), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Không được phép khởi tạo cấu trúc USB trực tiếp lên ổ đĩa hệ thống C:\\.");
            }

            log?.Report($"Đang tạo cấu trúc thư mục chuẩn trên {usbRoot}...");

            string[] folders =
            {
                @"ISO\Windows",
                @"ISO\Linux",
                @"ISO\Rescue",
                @"ventoy\script",
                @"ventoy\inject",
                @"OSUSB_Tools\catalogs",
                @"OSUSB_Tools\drivers_offline\network",
                @"OSUSB_Tools\drivers_offline\sdio",
                @"OSUSB_Tools\apps_offline",
                @"OSUSB_Tools\linux",
                @"Backups"
            };

            foreach (var folder in folders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.Combine(usbRoot, folder));
            }

            // Write marker file
            var markerObj = new
            {
                toolkitName = "OS USB Toolkit",
                version = "1.0.0",
                initializedUtc = DateTime.UtcNow.ToString("o")
            };
            var markerPath = Path.Combine(usbRoot, ToolkitPathResolver.MarkerRelativePath);
            File.WriteAllText(
                markerPath,
                JsonSerializer.Serialize(markerObj, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));

            // Copy catalogs and Linux script
            CopyAssetToUsb("os_profiles.json", Path.Combine(usbRoot, @"OSUSB_Tools\catalogs\os_profiles.json"), log);
            CopyAssetToUsb("apps_catalog.json", Path.Combine(usbRoot, @"OSUSB_Tools\catalogs\apps_catalog.json"), log);
            CopyAssetToUsb("iso_catalog.json", Path.Combine(usbRoot, @"OSUSB_Tools\catalogs\iso_catalog.json"), log);
            CopyAssetToUsb("linux_post_install.sh", Path.Combine(usbRoot, @"OSUSB_Tools\linux\post_install.sh"), log);

            // Generate Ventoy Unattend XMLs and Injection ZIP
            log?.Report("Đang tạo autounattend XML và gói Ventoy injection...");
            var unattendGen = new UnattendGeneratorService();
            unattendGen.WriteAllVentoyScripts(usbRoot);

            // Generate initial ventoy.json
            var isoManager = new IsoManagerService();
            var existingIsos = isoManager.ScanIsos(usbRoot);
            isoManager.SaveVentoyConfig(usbRoot, existingIsos, enablePostInstallInjection: true);
            log?.Report("Đã cập nhật ventoy\\ventoy.json.");

            // Deploy executables if requested and not already running from target USB
            if (deployCurrentExecutables)
            {
                var targetToolsDir = Path.Combine(usbRoot, "OSUSB_Tools");
                var currentDir = AppContext.BaseDirectory;
                if (!Path.GetFullPath(currentDir).StartsWith(Path.GetFullPath(usbRoot), StringComparison.OrdinalIgnoreCase))
                {
                    CopyIfExists(Path.Combine(currentDir, "OsUsbToolkit.exe"), Path.Combine(targetToolsDir, "OsUsbToolkit.exe"), log);
                    CopyIfExists(Path.Combine(currentDir, "OsUsbWinPE.exe"), Path.Combine(targetToolsDir, "OsUsbWinPE.exe"), log);
                }
            }

            log?.Report("Hoàn tất khởi tạo cấu trúc USB OS Toolkit!");
        }, cancellationToken);
    }

    public async Task<(bool Success, string Output)> InstallVentoyCliAsync(
        int physicalDiskNumber,
        string ventoy2DiskExePath,
        bool useGpt = true,
        bool enableSecureBoot = true,
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (physicalDiskNumber < 0)
        {
            return (false, "Không xác định được chỉ số ổ đĩa vật lý của USB.");
        }
        if (!File.Exists(ventoy2DiskExePath))
        {
            return (false, $"Không tìm thấy Ventoy2Disk.exe tại: {ventoy2DiskExePath}. Hãy tải Ventoy từ https://www.ventoy.net và chỉ đường dẫn tới Ventoy2Disk.exe.");
        }

        // Verify disk is actually USB before running Ventoy2Disk CLI
        var validUsb = GetRemovableUsbDrives().Any(d => d.DiskNumber == physicalDiskNumber);
        if (!validUsb)
        {
            return (false, $"An toàn ổ đĩa: Disk {physicalDiskNumber} không nằm trong danh sách USB gắn ngoài hợp lệ. Đã hủy thao tác.");
        }

        var args = new StringBuilder($"VTOYCLI /I /PhyDrive:{physicalDiskNumber}");
        if (useGpt) args.Append(" /GPT");
        if (enableSecureBoot) args.Append(" /S");

        log?.Report($"Đang chạy Ventoy CLI: {Path.GetFileName(ventoy2DiskExePath)} {args}");

        var psi = new ProcessStartInfo
        {
            FileName = ventoy2DiskExePath,
            Arguments = args.ToString(),
            WorkingDirectory = Path.GetDirectoryName(ventoy2DiskExePath) ?? "",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi);
        if (process == null) return (false, "Không thể khởi chạy tiến trình Ventoy2Disk.exe.");

        var stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        var combined = (stdout + Environment.NewLine + stderr).Trim();
        var success = process.ExitCode == 0;
        log?.Report(success ? "Cài đặt Ventoy lên USB thành công!" : $"Ventoy trả về mã lỗi {process.ExitCode}: {combined}");
        return (success, combined);
    }

    private static void CopyAssetToUsb(string assetFileName, string destinationPath, IProgress<string>? log)
    {
        var source = ToolkitPathResolver.ResolveAssetPath(assetFileName);
        if (File.Exists(source) && !Path.GetFullPath(source).Equals(Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(source, destinationPath, overwrite: true);
            log?.Report($"Đã sao chép tài nguyên: {assetFileName}");
        }
    }

    private static void CopyIfExists(string src, string dst, IProgress<string>? log)
    {
        if (File.Exists(src) && !Path.GetFullPath(src).Equals(Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(src, dst, overwrite: true);
            log?.Report($"Đã triển khai lên USB: {Path.GetFileName(dst)}");
        }
    }
}
