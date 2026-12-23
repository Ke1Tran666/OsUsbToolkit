using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

public class IsoManagerService
{
    private static readonly JsonSerializerOptions VentoyJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public List<IsoInfo> ScanIsos(string usbRoot)
    {
        var isos = new List<IsoInfo>();
        var isoRoot = Path.Combine(usbRoot, "ISO");
        if (!Directory.Exists(isoRoot)) return isos;

        foreach (var file in Directory.EnumerateFiles(isoRoot, "*.iso", SearchOption.AllDirectories))
        {
            var fi = new FileInfo(file);
            var relative = Path.GetRelativePath(usbRoot, file).Replace('\\', '/');
            var ventoyPath = "/" + relative.TrimStart('/');
            var category = DetectCategory(ventoyPath, fi.Name);

            isos.Add(new IsoInfo
            {
                FileName = fi.Name,
                FullPath = fi.FullName,
                RelativeVentoyPath = ventoyPath,
                Category = category,
                DetectedLabel = BuildFriendlyLabel(fi.Name, category),
                SizeBytes = fi.Length,
                LastModified = fi.LastWriteTime,
                UseAutoUnattend = category == OsCategory.Windows,
                UseWin11Bypass = fi.Name.Contains("11", StringComparison.OrdinalIgnoreCase) && category == OsCategory.Windows
            });
        }

        return isos.OrderBy(i => i.Category).ThenBy(i => i.FileName).ToList();
    }

    public static OsCategory DetectCategory(string pathOrName, string fileName)
    {
        var combined = (pathOrName + " " + fileName).ToLowerInvariant();
        if (combined.Contains("/windows/") || combined.Contains("win10") || combined.Contains("win11") ||
            combined.Contains("windows") || combined.Contains("win7") || combined.Contains("ltsc"))
        {
            return OsCategory.Windows;
        }
        if (combined.Contains("/rescue/") || combined.Contains("winpe") || combined.Contains("hiren") ||
            combined.Contains("anhdv") || combined.Contains("medic") || combined.Contains("gparted") ||
            combined.Contains("clonezilla"))
        {
            return OsCategory.Rescue;
        }
        if (combined.Contains("/linux/") || combined.Contains("ubuntu") || combined.Contains("fedora") ||
            combined.Contains("mint") || combined.Contains("debian") || combined.Contains("arch") ||
            combined.Contains("manjaro") || combined.Contains("kali") || combined.Contains("zorin") ||
            combined.Contains("pop-os") || combined.Contains("opensuse"))
        {
            return OsCategory.Linux;
        }
        return OsCategory.Other;
    }

    public static string BuildFriendlyLabel(string fileName, OsCategory category)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName)
            .Replace('_', ' ')
            .Replace('-', ' ');
        var lower = fileName.ToLowerInvariant();
        if (category == OsCategory.Windows && lower.Contains("11") && lower.Contains("ltsc"))
        {
            return $"[Win 11 LTSC] {stem}";
        }
        var prefix = category switch
        {
            OsCategory.Windows => "[Windows]",
            OsCategory.Linux => "[Linux]",
            OsCategory.Rescue => "[Rescue]",
            _ => "[OS]"
        };
        return $"{prefix} {stem}";
    }

    public async Task<IsoInfo> ImportIsoAsync(
        string sourceIsoPath,
        string usbRoot,
        OsCategory category,
        bool computeSha256 = false,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(sourceIsoPath))
        {
            throw new FileNotFoundException("Không tìm thấy file ISO nguồn.", sourceIsoPath);
        }

        var subFolder = category switch
        {
            OsCategory.Windows => "Windows",
            OsCategory.Linux => "Linux",
            OsCategory.Rescue => "Rescue",
            _ => ""
        };

        var targetDir = string.IsNullOrEmpty(subFolder)
            ? Path.Combine(usbRoot, "ISO")
            : Path.Combine(usbRoot, "ISO", subFolder);
        Directory.CreateDirectory(targetDir);

        var fileName = Path.GetFileName(sourceIsoPath);
        var destPath = Path.Combine(targetDir, fileName);

        var srcInfo = new FileInfo(sourceIsoPath);
        var totalBytes = srcInfo.Length;

        // Check free space on destination volume
        var rootDrive = Path.GetPathRoot(Path.GetFullPath(destPath));
        if (!string.IsNullOrEmpty(rootDrive))
        {
            var di = new DriveInfo(rootDrive);
            if (di.IsReady && di.AvailableFreeSpace < totalBytes + (50L * 1024 * 1024))
            {
                throw new IOException($"USB không đủ dung lượng trống! Cần {totalBytes / (1024.0 * 1024 * 1024):F2} GB, chỉ còn {di.AvailableFreeSpace / (1024.0 * 1024 * 1024):F2} GB.");
            }
        }

        string shaHex = string.Empty;
        const int bufferSize = 1024 * 1024; // 1 MB pooled buffer (no per-call LOH garbage)
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        long copiedBytes = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long lastReportMs = -200;

        try
        {
            using var sha = computeSha256 ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
            await using (var srcStream = new FileStream(sourceIsoPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var dstStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                int bytesRead;
                while ((bytesRead = await srcStream.ReadAsync(buffer.AsMemory(0, bufferSize), cancellationToken)) > 0)
                {
                    await dstStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    sha?.AppendData(buffer, 0, bytesRead);
                    copiedBytes += bytesRead;

                    if (progress != null && (copiedBytes == totalBytes || sw.ElapsedMilliseconds - lastReportMs >= 150))
                    {
                        lastReportMs = sw.ElapsedMilliseconds;
                        var pct = totalBytes > 0 ? (copiedBytes * 100.0) / totalBytes : 100.0;
                        var speedMb = sw.Elapsed.TotalSeconds > 0.2 ? (copiedBytes / (1024.0 * 1024.0)) / sw.Elapsed.TotalSeconds : 0;
                        progress.Report((pct, $"Đang chép {fileName}: {pct:F1}% ({speedMb:F1} MB/s)"));
                    }
                }
            }

            if (sha != null)
            {
                shaHex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        var relative = "/" + Path.GetRelativePath(usbRoot, destPath).Replace('\\', '/').TrimStart('/');
        return new IsoInfo
        {
            FileName = fileName,
            FullPath = destPath,
            RelativeVentoyPath = relative,
            Category = category,
            DetectedLabel = BuildFriendlyLabel(fileName, category),
            SizeBytes = totalBytes,
            Sha256 = shaHex,
            LastModified = DateTime.Now,
            UseAutoUnattend = category == OsCategory.Windows,
            UseWin11Bypass = fileName.Contains("11", StringComparison.OrdinalIgnoreCase) && category == OsCategory.Windows
        };
    }

    public VentoyConfig BuildVentoyConfig(IEnumerable<IsoInfo> isos, bool enablePostInstallInjection = true)
    {
        var isoList = isos.ToList();
        var config = new VentoyConfig
        {
            Control = new List<Dictionary<string, string>>
            {
                new() { ["VTOY_DEFAULT_MENU_MODE"] = "1" },
                new() { ["VTOY_TREE_VIEW_MENU_STYLE"] = "0" },
                new() { ["VTOY_FILT_DOT_UNDERSCORE_FILE"] = "1" },
                new() { ["VTOY_DEFAULT_SEARCH_ROOT"] = "/ISO" },
                new() { ["VTOY_WIN11_BYPASS_CHECK"] = "1" },
                new() { ["VTOY_WIN11_BYPASS_NRO"] = "1" }
            },
            MenuAlias = new List<VentoyMenuAlias>(),
            AutoInstall = new List<VentoyAutoInstallEntry>(),
            Injection = new List<VentoyInjectionEntry>()
        };

        foreach (var iso in isoList)
        {
            if (!string.IsNullOrWhiteSpace(iso.DetectedLabel))
            {
                config.MenuAlias.Add(new VentoyMenuAlias
                {
                    Image = iso.RelativeVentoyPath,
                    Alias = iso.DetectedLabel
                });
            }

            if (iso.Category == OsCategory.Windows && iso.UseAutoUnattend)
            {
                var templates = new List<string>();
                if (iso.UseWin11Bypass)
                {
                    templates.Add("/ventoy/script/autounattend_win11_bypass.xml");
                    templates.Add("/ventoy/script/autounattend_win11.xml");
                }
                else
                {
                    templates.Add("/ventoy/script/autounattend_win10.xml");
                    templates.Add("/ventoy/script/autounattend_win11_bypass.xml");
                }

                config.AutoInstall.Add(new VentoyAutoInstallEntry
                {
                    Image = iso.RelativeVentoyPath,
                    Template = templates
                });
            }
        }

        if (enablePostInstallInjection)
        {
            config.Injection.Add(new VentoyInjectionEntry
            {
                Parent = "/ISO/Windows",
                Archive = "/ventoy/inject/win_postinstall_hook.zip"
            });
        }

        if (config.MenuAlias.Count == 0) config.MenuAlias = null;
        if (config.AutoInstall.Count == 0) config.AutoInstall = null;
        if (config.Injection.Count == 0) config.Injection = null;

        return config;
    }

    public string SerializeVentoyConfig(VentoyConfig config)
    {
        return JsonSerializer.Serialize(config, VentoyJsonOptions);
    }

    public string SaveVentoyConfig(string usbRoot, IEnumerable<IsoInfo> isos, bool enablePostInstallInjection = true)
    {
        var ventoyDir = Path.Combine(usbRoot, "ventoy");
        Directory.CreateDirectory(ventoyDir);

        var config = BuildVentoyConfig(isos, enablePostInstallInjection);
        var json = SerializeVentoyConfig(config);
        var outputPath = Path.Combine(ventoyDir, "ventoy.json");
        File.WriteAllText(outputPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return outputPath;
    }
}
