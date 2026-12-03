using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

public class BackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public List<BackupSourceItem> DiscoverUserDataSources(string? userProfileRoot = null)
    {
        var profileRoot = string.IsNullOrWhiteSpace(userProfileRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfileRoot;

        var candidates = new List<(string Name, string RelativePath, string Category, bool SelectedByDefault)>
        {
            ("Desktop (Màn hình nền)", "Desktop", "Desktop", true),
            ("Documents (Tài liệu)", "Documents", "Documents", true),
            ("Downloads (Tải xuống)", "Downloads", "Downloads", true),
            ("Pictures (Hình ảnh)", "Pictures", "Pictures", true),
            ("Videos (Video)", "Videos", "Videos", false),
            ("Music (Âm nhạc)", "Music", "Music", false),
            ("Chrome Bookmarks", @"AppData\Local\Google\Chrome\User Data\Default\Bookmarks", "Browser_Chrome", true),
            ("Edge Bookmarks", @"AppData\Local\Microsoft\Edge\User Data\Default\Bookmarks", "Browser_Edge", true)
        };

        var items = new List<BackupSourceItem>();
        foreach (var (name, rel, cat, defaultSel) in candidates)
        {
            var fullPath = Path.Combine(profileRoot, rel);
            if (!Directory.Exists(fullPath) && !File.Exists(fullPath)) continue;

            var (bytes, count) = MeasurePathSafe(fullPath);
            items.Add(new BackupSourceItem
            {
                Name = name,
                SourcePath = fullPath,
                Category = cat,
                IsSelected = defaultSel,
                EstimatedBytes = bytes,
                EstimatedFiles = count
            });
        }

        return items;
    }

    private static readonly HashSet<string> SkippedSystemEntries = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN",
        "System Volume Information",
        "Recovery",
        "Config.Msi",
        "MSOCache",
        "$WinREAgent",
        "$SysReset",
        "pagefile.sys",
        "hiberfil.sys",
        "swapfile.sys",
        "DumpStack.log.tmp"
    };

    public Task<List<BackupSourceItem>> ScanCustomRootAsync(
        string rootPath,
        IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        return Task.Run(() => ScanCustomRoot(rootPath, status, ct), ct);
    }

    public List<BackupSourceItem> ScanCustomRoot(
        string rootPath,
        IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            throw new DirectoryNotFoundException($"Không tìm thấy thư mục hoặc ổ đĩa: {rootPath}");
        }

        var normalizedRoot = Path.GetFullPath(rootPath);
        var driveLetter = Path.GetPathRoot(normalizedRoot)?.TrimEnd('\\', ':') ?? "Custom";
        bool isDriveRoot = normalizedRoot.TrimEnd('\\').Equals(Path.GetPathRoot(normalizedRoot)?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        var prefixLabel = isDriveRoot ? $"[{driveLetter}:\\]" : $"[{Path.GetFileName(normalizedRoot.TrimEnd('\\'))}]";
        var categoryPrefix = isDriveRoot ? $"Drive_{driveLetter}" : $"Folder_{SanitizeSegment(Path.GetFileName(normalizedRoot.TrimEnd('\\')))}";

        var items = new List<BackupSourceItem>();

        // 1. Scan all top-level subfolders (recursively counting files & size)
        string[] subDirs = Array.Empty<string>();
        try
        {
            subDirs = Directory.GetDirectories(normalizedRoot);
        }
        catch
        {
            // Ignore unreadable root
        }

        foreach (var dir in subDirs.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var dirName = Path.GetFileName(dir);
            if (string.IsNullOrEmpty(dirName) || SkippedSystemEntries.Contains(dirName)) continue;

            try
            {
                var attr = File.GetAttributes(dir);
                if ((attr & FileAttributes.ReparsePoint) != 0) continue;
            }
            catch
            {
                continue;
            }

            status?.Report($"Đang quét thư mục: {dir}...");
            var (bytes, count) = MeasurePathSafe(dir, ct);
            items.Add(new BackupSourceItem
            {
                Name = $"{prefixLabel} {dirName}",
                SourcePath = dir,
                Category = $"{categoryPrefix}_{SanitizeSegment(dirName)}",
                IsSelected = true,
                EstimatedBytes = bytes,
                EstimatedFiles = count
            });
        }

        // 2. Scan all files directly in the root folder/drive
        string[] rootFiles = Array.Empty<string>();
        try
        {
            rootFiles = Directory.GetFiles(normalizedRoot);
        }
        catch
        {
            // Ignore
        }

        foreach (var file in rootFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var fileName = Path.GetFileName(file);
            if (string.IsNullOrEmpty(fileName) || SkippedSystemEntries.Contains(fileName)) continue;

            try
            {
                var fi = new FileInfo(file);
                items.Add(new BackupSourceItem
                {
                    Name = $"{prefixLabel} {fileName}",
                    SourcePath = fi.FullName,
                    Category = $"{categoryPrefix}_RootFiles",
                    IsSelected = true,
                    EstimatedBytes = fi.Length,
                    EstimatedFiles = 1
                });
            }
            catch
            {
                // Ignore inaccessible file
            }
        }

        return items;
    }

    public List<string> DiscoverOfflineWindowsUserProfiles()
    {
        var profiles = new List<string>();
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Public", "Default", "Default User", "All Users", "defaultuser0"
        };

        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                var usersDir = Path.Combine(drive.RootDirectory.FullName, "Users");
                if (!Directory.Exists(usersDir)) continue;

                foreach (var dir in Directory.GetDirectories(usersDir))
                {
                    var name = Path.GetFileName(dir);
                    if (!excluded.Contains(name))
                    {
                        profiles.Add(dir);
                    }
                }
            }
            catch
            {
                // Ignore inaccessible drives
            }
        }

        return profiles;
    }

    public async Task<BackupManifest> CreateBackupAsync(
        IEnumerable<BackupSourceItem> selectedSources,
        string destinationRoot,
        bool includeWifiProfiles = true,
        bool includeExportedDrivers = false,
        bool computeSha256 = true,
        IProgress<BackupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var sources = selectedSources.Where(s => s.IsSelected && s.Exists).ToList();
        var backupId = $"Backup_{Environment.MachineName}_{DateTime.Now:yyyyMMdd_HHmmss}";
        var backupFolder = Path.Combine(destinationRoot, backupId);
        Directory.CreateDirectory(backupFolder);

        var manifest = new BackupManifest
        {
            BackupId = backupId,
            CreatedUtc = DateTime.UtcNow,
            SourceMachineName = Environment.MachineName,
            SourceUserName = Environment.UserName,
            IncludesWifiProfiles = includeWifiProfiles,
            IncludesExportedDrivers = includeExportedDrivers
        };

        var fullDestRoot = Path.GetFullPath(destinationRoot).TrimEnd('\\') + "\\";

        // Enumerate all files to copy
        var fileWorkList = new List<(string Category, string SourceFile, string RelativeDest, long Length)>();
        foreach (var src in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(src.SourcePath))
            {
                var fullSrcFile = Path.GetFullPath(src.SourcePath);
                if (fullSrcFile.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase)) continue;
                var fi = new FileInfo(src.SourcePath);
                var rel = Path.Combine("Data", SanitizeSegment(src.Category), fi.Name);
                fileWorkList.Add((src.Category, fi.FullName, rel, fi.Length));
            }
            else if (Directory.Exists(src.SourcePath))
            {
                foreach (var file in EnumerateFilesSafe(src.SourcePath, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var fullSrcFile = Path.GetFullPath(file);
                        if (fullSrcFile.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase)) continue;
                        var fi = new FileInfo(file);
                        var innerRel = Path.GetRelativePath(src.SourcePath, file);
                        var rel = Path.Combine("Data", SanitizeSegment(src.Category), innerRel);
                        fileWorkList.Add((src.Category, file, rel, fi.Length));
                    }
                    catch (Exception ex)
                    {
                        manifest.Warnings.Add($"Bỏ qua {file}: {ex.Message}");
                        manifest.SkippedFiles++;
                    }
                }
            }
        }

        long totalBytes = fileWorkList.Sum(f => f.Length);
        int totalFiles = fileWorkList.Count;

        // Check destination free space
        var destRootDrive = Path.GetPathRoot(Path.GetFullPath(backupFolder));
        if (!string.IsNullOrEmpty(destRootDrive))
        {
            var di = new DriveInfo(destRootDrive);
            if (di.IsReady && di.AvailableFreeSpace < totalBytes + (50L * 1024 * 1024))
            {
                throw new IOException(
                    $"Ổ đích không đủ dung lượng! Cần {BackupSourceItem.FormatBytes(totalBytes)}, chỉ còn {BackupSourceItem.FormatBytes(di.AvailableFreeSpace)}.");
            }
        }

        long processedBytes = 0;
        int processedFiles = 0;

        foreach (var item in fileWorkList)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destFullPath = Path.Combine(backupFolder, item.RelativeDest);
            try
            {
                var dir = Path.GetDirectoryName(destFullPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                string sha = await CopyFileAndHashAsync(item.SourceFile, destFullPath, computeSha256, cancellationToken);

                manifest.Files.Add(new BackupFileEntry
                {
                    Category = item.Category,
                    OriginalPath = item.SourceFile,
                    RelativeBackupPath = item.RelativeDest.Replace('\\', '/'),
                    SizeBytes = item.Length,
                    Sha256 = sha
                });

                processedBytes += item.Length;
                processedFiles++;

                progress?.Report(new BackupProgress
                {
                    CurrentFile = item.RelativeDest,
                    ProcessedFiles = processedFiles,
                    TotalFiles = totalFiles,
                    ProcessedBytes = processedBytes,
                    TotalBytes = totalBytes,
                    StatusMessage = $"Đang sao lưu ({processedFiles}/{totalFiles}): {Path.GetFileName(item.SourceFile)}"
                });
            }
            catch (Exception ex)
            {
                manifest.SkippedFiles++;
                manifest.Warnings.Add($"Không thể sao lưu '{item.SourceFile}': {ex.Message}");
            }
        }

        // Export Wi-Fi profiles if requested
        if (includeWifiProfiles)
        {
            progress?.Report(new BackupProgress
            {
                ProcessedFiles = processedFiles,
                TotalFiles = totalFiles,
                ProcessedBytes = processedBytes,
                TotalBytes = totalBytes,
                StatusMessage = "Đang xuất cấu hình mạng Wi-Fi..."
            });

            var wifiDir = Path.Combine(backupFolder, "WifiProfiles");
            Directory.CreateDirectory(wifiDir);
            var wifiOk = await RunSilentCommandAsync("netsh", $"wlan export profile key=clear folder=\"{wifiDir}\"", cancellationToken);
            if (!wifiOk)
            {
                manifest.Warnings.Add("Không thể xuất Wi-Fi profiles (có thể máy không có card Wi-Fi hoặc chạy trong WinPE).");
            }
        }

        // Export current drivers if requested
        if (includeExportedDrivers)
        {
            progress?.Report(new BackupProgress
            {
                ProcessedFiles = processedFiles,
                TotalFiles = totalFiles,
                ProcessedBytes = processedBytes,
                TotalBytes = totalBytes,
                StatusMessage = "Đang xuất driver hệ thống hiện tại (pnputil)..."
            });

            var drvDir = Path.Combine(backupFolder, "ExportedDrivers");
            Directory.CreateDirectory(drvDir);
            var drvOk = await RunSilentCommandAsync("pnputil", $"/export-driver * \"{drvDir}\"", cancellationToken);
            if (!drvOk)
            {
                manifest.Warnings.Add("Không thể xuất driver bằng pnputil (yêu cầu quyền Administrator).");
            }
        }

        manifest.TotalFiles = manifest.Files.Count;
        manifest.TotalBytes = processedBytes;

        var manifestPath = Path.Combine(backupFolder, "backup_manifest.json");
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false), cancellationToken);

        progress?.Report(new BackupProgress
        {
            ProcessedFiles = totalFiles,
            TotalFiles = totalFiles,
            ProcessedBytes = totalBytes,
            TotalBytes = totalBytes,
            StatusMessage = $"Hoàn tất sao lưu {manifest.TotalFiles} tệp tại {backupFolder}"
        });

        return manifest;
    }

    public async Task<(int RestoredCount, int FailedCount, List<string> Logs)> RestoreBackupAsync(
        string manifestPath,
        string? targetUserProfileRoot = null,
        bool verifySha256 = true,
        IProgress<BackupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException("Không tìm thấy file backup_manifest.json.", manifestPath);
        }

        var backupRoot = Path.GetDirectoryName(manifestPath)!;
        var json = await File.ReadAllTextAsync(manifestPath, cancellationToken);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(json)
            ?? throw new InvalidDataException("File backup_manifest.json không hợp lệ.");

        var targetProfile = string.IsNullOrWhiteSpace(targetUserProfileRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : targetUserProfileRoot;

        var logs = new List<string>();
        int restored = 0;
        int failed = 0;
        long processedBytes = 0;
        int totalFiles = manifest.Files.Count;

        foreach (var entry in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var srcBackupFile = Path.Combine(backupRoot, entry.RelativeBackupPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(srcBackupFile))
            {
                failed++;
                logs.Add($"Thiếu tệp trong bản sao lưu: {entry.RelativeBackupPath}");
                continue;
            }

            try
            {
                if (verifySha256 && !string.IsNullOrEmpty(entry.Sha256))
                {
                    var actualHash = await ComputeSha256Async(srcBackupFile, cancellationToken);
                    if (!actualHash.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        failed++;
                        logs.Add($"Lỗi toàn vẹn SHA-256: {entry.RelativeBackupPath}");
                        continue;
                    }
                }

                var destFile = ResolveRestoreDestination(entry, targetProfile);
                var destDir = Path.GetDirectoryName(destFile);
                if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

                await CopyFileAndHashAsync(srcBackupFile, destFile, computeHash: false, cancellationToken);
                restored++;
                processedBytes += entry.SizeBytes;

                progress?.Report(new BackupProgress
                {
                    CurrentFile = destFile,
                    ProcessedFiles = restored + failed,
                    TotalFiles = totalFiles,
                    ProcessedBytes = processedBytes,
                    TotalBytes = manifest.TotalBytes,
                    StatusMessage = $"Đang khôi phục ({restored}/{totalFiles}): {Path.GetFileName(destFile)}"
                });
            }
            catch (Exception ex)
            {
                failed++;
                logs.Add($"Lỗi khôi phục '{entry.RelativeBackupPath}': {ex.Message}");
            }
        }

        // Restore Wi-Fi profiles if present
        var wifiDir = Path.Combine(backupRoot, "WifiProfiles");
        if (Directory.Exists(wifiDir))
        {
            foreach (var xml in Directory.EnumerateFiles(wifiDir, "*.xml"))
            {
                var ok = await RunSilentCommandAsync("netsh", $"wlan add profile filename=\"{xml}\"", cancellationToken);
                logs.Add(ok ? $"Đã khôi phục Wi-Fi profile: {Path.GetFileName(xml)}" : $"Không thể nhập Wi-Fi: {Path.GetFileName(xml)}");
            }
        }

        return (restored, failed, logs);
    }

    public static string ResolveRestoreDestination(BackupFileEntry entry, string targetUserProfile)
    {
        // Map known standard categories into the new OS user profile
        var relativeParts = entry.RelativeBackupPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Expected format: Data/<Category>/<inner...>
        if (relativeParts.Length >= 3 && relativeParts[0].Equals("Data", StringComparison.OrdinalIgnoreCase))
        {
            var cat = relativeParts[1];
            var inner = Path.Combine(relativeParts.Skip(2).ToArray());

            return cat switch
            {
                "Desktop" => Path.Combine(targetUserProfile, "Desktop", inner),
                "Documents" => Path.Combine(targetUserProfile, "Documents", inner),
                "Downloads" => Path.Combine(targetUserProfile, "Downloads", inner),
                "Pictures" => Path.Combine(targetUserProfile, "Pictures", inner),
                "Videos" => Path.Combine(targetUserProfile, "Videos", inner),
                "Music" => Path.Combine(targetUserProfile, "Music", inner),
                "Browser_Chrome" => Path.Combine(targetUserProfile, @"AppData\Local\Google\Chrome\User Data\Default", inner),
                "Browser_Edge" => Path.Combine(targetUserProfile, @"AppData\Local\Microsoft\Edge\User Data\Default", inner),
                _ => Path.Combine(targetUserProfile, "Restored_Backups", cat, inner)
            };
        }

        return Path.Combine(targetUserProfile, "Restored_Backups", Path.GetFileName(entry.OriginalPath));
    }

    private static async Task<string> CopyFileAndHashAsync(string source, string dest, bool computeHash, CancellationToken ct)
    {
        const int bufferSize = 256 * 1024;
        var buffer = new byte[bufferSize];
        using var sha = computeHash ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;

        await using var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize, useAsync: true);
        await using var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, useAsync: true);

        int read;
        while ((read = await src.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct);
            sha?.AppendData(buffer, 0, read);
        }

        return sha != null ? Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant() : string.Empty;
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 256 * 1024, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static (long Bytes, int Files) MeasurePathSafe(string path, CancellationToken ct = default)
    {
        if (File.Exists(path))
        {
            return (new FileInfo(path).Length, 1);
        }

        long bytes = 0;
        int files = 0;
        foreach (var file in EnumerateFilesSafe(path, ct))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                bytes += new FileInfo(file).Length;
                files++;
            }
            catch
            {
                // Ignore
            }
        }
        return (bytes, files);
    }

    private static IEnumerable<string> EnumerateFilesSafe(string rootDir, CancellationToken ct = default)
    {
        var pending = new Stack<string>();
        pending.Push(rootDir);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var current = pending.Pop();
            string[] files;
            try
            {
                files = Directory.GetFiles(current);
            }
            catch
            {
                continue;
            }

            foreach (var f in files)
            {
                var name = Path.GetFileName(f);
                if (SkippedSystemEntries.Contains(name)) continue;
                yield return f;
            }

            try
            {
                foreach (var sub in Directory.GetDirectories(current))
                {
                    var name = Path.GetFileName(sub);
                    if (SkippedSystemEntries.Contains(name)) continue;
                    var attr = File.GetAttributes(sub);
                    if ((attr & FileAttributes.ReparsePoint) != 0) continue; // Avoid symlink loops
                    pending.Push(sub);
                }
            }
            catch
            {
                // Ignore inaccessible subfolder
            }
        }
    }

    private static string SanitizeSegment(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "Custom" : clean;
    }

    private static async Task<bool> RunSilentCommandAsync(string fileName, string args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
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
}
