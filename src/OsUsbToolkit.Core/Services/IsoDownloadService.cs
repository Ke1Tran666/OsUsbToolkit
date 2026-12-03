using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

public class IsoDownloadService
{
    private readonly HttpClient _httpClient;

    public IsoDownloadService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? CreateDefaultHttpClient();
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("OsUsbToolkit/1.0 (+https://github.com/os-usb-toolkit)");
        return client;
    }

    public List<IsoDownloadCatalogItem> LoadCatalog(string? customPath = null)
    {
        var path = customPath ?? ToolkitPathResolver.ResolveAssetPath("iso_catalog.json");
        if (!File.Exists(path)) return new List<IsoDownloadCatalogItem>();

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<List<IsoDownloadCatalogItem>>(json) ?? new List<IsoDownloadCatalogItem>();
    }

    public static string? ExtractIsoFileNameFromDirectoryHtml(string htmlContent, string regexPattern)
    {
        if (string.IsNullOrWhiteSpace(htmlContent) || string.IsNullOrWhiteSpace(regexPattern))
            return null;

        var matches = Regex.Matches(htmlContent, regexPattern, RegexOptions.IgnoreCase);
        var distinct = matches
            .Select(m => m.Value.Trim())
            .Where(v => v.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(v => v, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return distinct.FirstOrDefault();
    }

    public static string? ParseExpectedSha256(string checksumFileContent, string targetFileName)
    {
        if (string.IsNullOrWhiteSpace(checksumFileContent) || string.IsNullOrWhiteSpace(targetFileName))
            return null;

        var lines = checksumFileContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (!line.Contains(targetFileName, StringComparison.OrdinalIgnoreCase)) continue;

            // Format 1: GNU sha256sum -> "<64-hex>  filename" or "<64-hex> *filename"
            var gnuMatch = Regex.Match(line, @"^([a-fA-F0-9]{64})\s+[*]?(.+)$");
            if (gnuMatch.Success)
            {
                var entryName = Path.GetFileName(gnuMatch.Groups[2].Value.Trim());
                if (entryName.Equals(targetFileName, StringComparison.OrdinalIgnoreCase))
                {
                    return gnuMatch.Groups[1].Value.ToLowerInvariant();
                }
            }

            // Format 2: BSD / Fedora -> "SHA256 (filename) = <64-hex>"
            var bsdMatch = Regex.Match(line, @"^SHA256\s*\(([^)]+)\)\s*=\s*([a-fA-F0-9]{64})$", RegexOptions.IgnoreCase);
            if (bsdMatch.Success)
            {
                var entryName = Path.GetFileName(bsdMatch.Groups[1].Value.Trim());
                if (entryName.Equals(targetFileName, StringComparison.OrdinalIgnoreCase))
                {
                    return bsdMatch.Groups[2].Value.ToLowerInvariant();
                }
            }
        }

        return null;
    }

    public async Task<(string ResolvedUrl, string FileName, string? ExpectedSha256)> ResolveDownloadTargetAsync(
        IsoDownloadCatalogItem item,
        CancellationToken ct = default)
    {
        string resolvedUrl = item.DownloadUrl;
        string fileName = item.SuggestedFileName;

        if (item.DownloadKind == IsoDownloadKind.DirectoryResolve)
        {
            if (string.IsNullOrWhiteSpace(item.DirectoryIndexUrl))
                throw new InvalidOperationException("Thiếu địa chỉ thư mục phát hành chính thức.");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));

            var html = await _httpClient.GetStringAsync(item.DirectoryIndexUrl, timeoutCts.Token);
            var matchedFile = ExtractIsoFileNameFromDirectoryHtml(html, item.IsoFilenamePattern);
            if (string.IsNullOrWhiteSpace(matchedFile))
            {
                throw new InvalidOperationException($"Không tìm thấy file ISO khớp mẫu '{item.IsoFilenamePattern}' tại {item.DirectoryIndexUrl}.");
            }

            fileName = matchedFile;
            var baseUri = item.DirectoryIndexUrl.EndsWith('/') ? item.DirectoryIndexUrl : item.DirectoryIndexUrl + "/";
            resolvedUrl = baseUri + matchedFile;
        }
        else if (!string.IsNullOrWhiteSpace(resolvedUrl) && string.IsNullOrWhiteSpace(fileName))
        {
            fileName = ExtractFileNameFromUrl(resolvedUrl, "downloaded_os.iso");
        }

        string? expectedSha = null;
        if (!string.IsNullOrWhiteSpace(item.ChecksumFileUrl) && !string.IsNullOrWhiteSpace(fileName))
        {
            try
            {
                using var sumCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                sumCts.CancelAfter(TimeSpan.FromSeconds(20));
                var sumContent = await _httpClient.GetStringAsync(item.ChecksumFileUrl, sumCts.Token);
                expectedSha = ParseExpectedSha256(sumContent, fileName);
            }
            catch
            {
                // Non-fatal: checksum server might be slow; download can still proceed
            }
        }

        return (resolvedUrl, fileName, expectedSha);
    }

    public async Task<IsoDownloadResult> DownloadCatalogItemToUsbAsync(
        IsoDownloadCatalogItem item,
        string usbRoot,
        bool verifyChecksum = true,
        bool autoUpdateVentoyConfig = true,
        IProgress<IsoDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report(new IsoDownloadProgress
        {
            Stage = "Resolving",
            StatusMessage = $"Đang kiểm tra link tải chính hãng cho {item.Name}..."
        });

        var (resolvedUrl, fileName, expectedSha) = await ResolveDownloadTargetAsync(item, ct);

        return await DownloadDirectUrlToUsbAsync(
            resolvedUrl,
            usbRoot,
            item.Category,
            fileName,
            expectedSha,
            verifyChecksum,
            autoUpdateVentoyConfig,
            isExternalTool: item.DownloadKind == IsoDownloadKind.MicrosoftTool,
            progress,
            ct);
    }

    public async Task<IsoDownloadResult> DownloadDirectUrlToUsbAsync(
        string downloadUrl,
        string usbRoot,
        OsCategory category,
        string? customFileName = null,
        string? expectedSha256 = null,
        bool verifyChecksum = true,
        bool autoUpdateVentoyConfig = true,
        bool isExternalTool = false,
        IProgress<IsoDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Đường dẫn URL không hợp lệ (cần bắt đầu bằng http:// hoặc https://).");
        }

        string targetDir;
        if (isExternalTool)
        {
            targetDir = Path.Combine(usbRoot, "OSUSB_Tools", "downloads");
        }
        else
        {
            var subFolder = category switch
            {
                OsCategory.Windows => "Windows",
                OsCategory.Linux => "Linux",
                OsCategory.Rescue => "Rescue",
                _ => ""
            };
            targetDir = string.IsNullOrEmpty(subFolder)
                ? Path.Combine(usbRoot, "ISO")
                : Path.Combine(usbRoot, "ISO", subFolder);
        }

        Directory.CreateDirectory(targetDir);

        var fileName = SanitizeFileName(string.IsNullOrWhiteSpace(customFileName)
            ? ExtractFileNameFromUrl(downloadUrl, isExternalTool ? "MicrosoftTool.exe" : "DownloadedOS.iso")
            : customFileName);

        if (!isExternalTool && !fileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
        {
            fileName += ".iso";
        }

        var finalPath = Path.Combine(targetDir, fileName);
        var partPath = finalPath + ".part";

        long existingPartLength = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (existingPartLength > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existingPartLength, null);
        }

        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

        // If server doesn't support Range (or returned 416), restart cleanly from 0
        HttpResponseMessage activeResponse = response;
        if (existingPartLength > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            response.Dispose();
            existingPartLength = 0;
            if (File.Exists(partPath)) File.Delete(partPath);
            activeResponse = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        }

        using (activeResponse)
        {
            activeResponse.EnsureSuccessStatusCode();

            bool isResuming = existingPartLength > 0 && activeResponse.StatusCode == HttpStatusCode.PartialContent;
            if (!isResuming)
            {
                existingPartLength = 0;
            }

            // Refine filename from Content-Disposition if customFileName wasn't forced
            if (string.IsNullOrWhiteSpace(customFileName))
            {
                var dispName = activeResponse.Content.Headers.ContentDisposition?.FileNameStar
                            ?? activeResponse.Content.Headers.ContentDisposition?.FileName?.Trim('"');
                if (!string.IsNullOrWhiteSpace(dispName) && dispName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
                {
                    fileName = SanitizeFileName(Path.GetFileName(dispName));
                    finalPath = Path.Combine(targetDir, fileName);
                    partPath = finalPath + ".part";
                }
            }

            long? contentLen = activeResponse.Content.Headers.ContentLength;
            long totalBytes = contentLen.HasValue ? existingPartLength + contentLen.Value : 0;

            // Pre-flight disk space check on destination drive
            if (totalBytes > 0)
            {
                var rootDrive = Path.GetPathRoot(Path.GetFullPath(finalPath));
                if (!string.IsNullOrEmpty(rootDrive))
                {
                    var di = new DriveInfo(rootDrive);
                    long needed = Math.Max(0, totalBytes - existingPartLength) + (50L * 1024 * 1024);
                    if (di.IsReady && di.AvailableFreeSpace < needed)
                    {
                        throw new IOException(
                            $"USB không đủ dung lượng trống để tải {fileName}! Cần thêm {needed / (1024.0 * 1024 * 1024):F2} GB, chỉ còn {di.AvailableFreeSpace / (1024.0 * 1024 * 1024):F2} GB.");
                    }
                }
            }

            progress?.Report(new IsoDownloadProgress
            {
                Stage = "Downloading",
                BytesDownloaded = existingPartLength,
                TotalBytes = totalBytes,
                StatusMessage = isResuming
                    ? $"Đang tiếp tục tải (Resume) {fileName} từ {existingPartLength / (1024.0 * 1024.0):F1} MB..."
                    : $"Đang tải {fileName}..."
            });

            const int bufferSize = 256 * 1024;
            var buffer = new byte[bufferSize];
            long downloadedBytes = existingPartLength;
            long sessionBytes = 0;
            var sw = Stopwatch.StartNew();
            var lastReport = TimeSpan.Zero;

            await using (var remoteStream = await activeResponse.Content.ReadAsStreamAsync(ct))
            await using (var fileStream = new FileStream(
                partPath,
                isResuming ? FileMode.Append : FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize,
                useAsync: true))
            {
                int read;
                while ((read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloadedBytes += read;
                    sessionBytes += read;

                    if (sw.Elapsed - lastReport >= TimeSpan.FromMilliseconds(250))
                    {
                        lastReport = sw.Elapsed;
                        double speedMb = sw.Elapsed.TotalSeconds > 0.1
                            ? (sessionBytes / (1024.0 * 1024.0)) / sw.Elapsed.TotalSeconds
                            : 0;
                        double? etaSec = (totalBytes > 0 && speedMb > 0.01)
                            ? ((totalBytes - downloadedBytes) / (1024.0 * 1024.0)) / speedMb
                            : null;

                        progress?.Report(new IsoDownloadProgress
                        {
                            Stage = "Downloading",
                            BytesDownloaded = downloadedBytes,
                            TotalBytes = totalBytes,
                            SpeedMbPerSec = speedMb,
                            EtaSeconds = etaSec,
                            StatusMessage = FormatDownloadStatus(fileName, downloadedBytes, totalBytes, speedMb, etaSec)
                        });
                    }
                }
            }
        }

        if (File.Exists(finalPath)) File.Delete(finalPath);
        File.Move(partPath, finalPath);

        string actualSha = string.Empty;
        bool? checksumVerified = null;

        if (verifyChecksum && !string.IsNullOrWhiteSpace(expectedSha256))
        {
            progress?.Report(new IsoDownloadProgress
            {
                Stage = "Verifying",
                BytesDownloaded = new FileInfo(finalPath).Length,
                TotalBytes = new FileInfo(finalPath).Length,
                StatusMessage = $"Đang kiểm chứng toàn vẹn SHA-256 cho {fileName}..."
            });

            actualSha = await ComputeSha256Async(finalPath, ct);
            checksumVerified = actualSha.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase);

            if (checksumVerified == false)
            {
                return new IsoDownloadResult
                {
                    Success = false,
                    SavedFilePath = finalPath,
                    ResolvedUrl = downloadUrl,
                    ActualSha256 = actualSha,
                    ExpectedSha256 = expectedSha256,
                    ChecksumVerified = false,
                    Message = $"CẢNH BÁO: Mã băm SHA-256 không khớp bản chính hãng! (Kỳ vọng: {expectedSha256[..12]}..., Thực tế: {actualSha[..12]}...)"
                };
            }
        }

        if (!isExternalTool && autoUpdateVentoyConfig && Directory.Exists(usbRoot))
        {
            progress?.Report(new IsoDownloadProgress
            {
                Stage = "UpdatingVentoy",
                BytesDownloaded = 100,
                TotalBytes = 100,
                StatusMessage = "Đang tự động cập nhật ventoy.json & template cài đặt..."
            });

            var isoManager = new IsoManagerService();
            var unattend = new UnattendGeneratorService();
            unattend.WriteAllVentoyScripts(usbRoot);
            var allIsos = isoManager.ScanIsos(usbRoot);
            isoManager.SaveVentoyConfig(usbRoot, allIsos, enablePostInstallInjection: true);
        }

        var doneMsg = checksumVerified == true
            ? $"Đã tải xong {fileName} và xác thực SHA-256 chính hãng thành công!"
            : $"Đã tải xong {fileName} vào {finalPath}.";

        progress?.Report(new IsoDownloadProgress
        {
            Stage = "Completed",
            BytesDownloaded = 100,
            TotalBytes = 100,
            StatusMessage = doneMsg
        });

        return new IsoDownloadResult
        {
            Success = true,
            SavedFilePath = finalPath,
            ResolvedUrl = downloadUrl,
            ActualSha256 = actualSha,
            ExpectedSha256 = expectedSha256,
            ChecksumVerified = checksumVerified,
            Message = doneMsg
        };
    }

    private static string FormatDownloadStatus(string fileName, long downloaded, long total, double speedMb, double? etaSec)
    {
        var dlMb = downloaded / (1024.0 * 1024.0);
        if (total > 0)
        {
            var totMb = total / (1024.0 * 1024.0);
            var pct = (downloaded * 100.0) / total;
            var etaText = etaSec.HasValue ? $" | Còn ~{TimeSpan.FromSeconds(etaSec.Value):mm\\:ss}" : "";
            return $"Đang tải {fileName}: {pct:F1}% ({dlMb:F1} / {totMb:F1} MB) — {speedMb:F1} MB/s{etaText}";
        }
        return $"Đang tải {fileName}: {dlMb:F1} MB — {speedMb:F1} MB/s";
    }

    private static string ExtractFileNameFromUrl(string url, string fallback)
    {
        try
        {
            var uri = new Uri(url);
            var name = Path.GetFileName(uri.LocalPath);
            return string.IsNullOrWhiteSpace(name) ? fallback : Uri.UnescapeDataString(name);
        }
        catch
        {
            return fallback;
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "DownloadedOS.iso" : clean;
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
