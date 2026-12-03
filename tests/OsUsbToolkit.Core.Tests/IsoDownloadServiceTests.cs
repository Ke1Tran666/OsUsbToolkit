using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;
using Xunit;

namespace OsUsbToolkit.Core.Tests;

public class IsoDownloadServiceTests
{
    [Fact]
    public void LoadCatalog_ContainsOfficialWindowsLinuxAndRescueEntries()
    {
        var service = new IsoDownloadService();
        var catalog = service.LoadCatalog();

        Assert.NotEmpty(catalog);
        Assert.Contains(catalog, i => i.Category == OsCategory.Windows && i.Id == "win11-microsoft-portal");
        Assert.Contains(catalog, i => i.Category == OsCategory.Windows && i.Id == "win11-ltsc-2024");
        Assert.Contains(catalog, i => i.Category == OsCategory.Linux && i.Id == "ubuntu-2404-lts");
        Assert.Contains(catalog, i => i.Category == OsCategory.Linux && i.Id == "linux-mint-22-xfce");
        Assert.Contains(catalog, i => i.Category == OsCategory.Rescue && i.Id == "hirens-bootcd-pe");
    }

    [Fact]
    public void ExtractIsoFileNameFromDirectoryHtml_SelectsLatestUbuntuIso()
    {
        const string sampleHtml = """
            <html><body>
            <a href="SHA256SUMS">SHA256SUMS</a>
            <a href="ubuntu-24.04.1-desktop-amd64.iso">ubuntu-24.04.1-desktop-amd64.iso</a>
            <a href="ubuntu-24.04.5.1-desktop-amd64.iso">ubuntu-24.04.5.1-desktop-amd64.iso</a>
            <a href="ubuntu-24.04.5.1-live-server-amd64.iso">ubuntu-24.04.5.1-live-server-amd64.iso</a>
            </body></html>
            """;

        var matched = IsoDownloadService.ExtractIsoFileNameFromDirectoryHtml(
            sampleHtml,
            @"ubuntu-24\.04[0-9.]*-desktop-amd64\.iso");

        Assert.Equal("ubuntu-24.04.5.1-desktop-amd64.iso", matched);
    }

    [Fact]
    public void ParseExpectedSha256_SupportsGnuAndBsdChecksumFormats()
    {
        const string hash1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string hash2 = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        var content = $"""
            {hash1} *ubuntu-24.04.5.1-desktop-amd64.iso
            SHA256 (Fedora-Workstation-Live-45-1.4.x86_64.iso) = {hash2}
            """;

        Assert.Equal(hash1, IsoDownloadService.ParseExpectedSha256(content, "ubuntu-24.04.5.1-desktop-amd64.iso"));
        Assert.Equal(hash2, IsoDownloadService.ParseExpectedSha256(content, "Fedora-Workstation-Live-45-1.4.x86_64.iso"));
    }

    [Fact]
    public async Task DownloadDirectUrlToUsbAsync_SupportsResumeSha256AndUpdatesVentoyJson()
    {
        var payload = Encoding.UTF8.GetBytes("FAKE_OFFICIAL_LINUX_ISO_BINARY_PAYLOAD_1234567890_ABCDEF");
        var expectedSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

        var handler = new FakeRangeHttpHandler(payload);
        using var httpClient = new HttpClient(handler);
        var service = new IsoDownloadService(httpClient);

        var tempUsb = Path.Combine(Path.GetTempPath(), "OsUsbToolkit_DlTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(tempUsb, "ISO", "Linux"));

        // Pre-seed partial download (.part) with first 15 bytes to verify HTTP Range resume!
        var partPath = Path.Combine(tempUsb, "ISO", "Linux", "ubuntu-test.iso.part");
        await File.WriteAllBytesAsync(partPath, payload[..15]);

        try
        {
            var result = await service.DownloadDirectUrlToUsbAsync(
                "https://releases.example.org/ubuntu-test.iso",
                tempUsb,
                OsCategory.Linux,
                customFileName: "ubuntu-test.iso",
                expectedSha256: expectedSha,
                verifyChecksum: true,
                autoUpdateVentoyConfig: true);

            Assert.True(result.Success);
            Assert.True(result.ChecksumVerified);
            Assert.Equal(expectedSha, result.ActualSha256);
            Assert.True(handler.ReceivedRangeHeader);
            Assert.True(File.Exists(result.SavedFilePath));
            Assert.Equal(payload, await File.ReadAllBytesAsync(result.SavedFilePath));
            Assert.True(File.Exists(Path.Combine(tempUsb, "ventoy", "ventoy.json")));
        }
        finally
        {
            if (Directory.Exists(tempUsb)) Directory.Delete(tempUsb, true);
        }
    }

    private sealed class FakeRangeHttpHandler : HttpMessageHandler
    {
        private readonly byte[] _data;
        public bool ReceivedRangeHeader { get; private set; }

        public FakeRangeHttpHandler(byte[] data) => _data = data;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.Range?.Ranges.FirstOrDefault()?.From is long start && start > 0 && start < _data.Length)
            {
                ReceivedRangeHeader = true;
                var slice = _data[(int)start..];
                var resp = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(slice)
                };
                resp.Content.Headers.ContentLength = slice.Length;
                resp.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, _data.Length - 1, _data.Length);
                return Task.FromResult(resp);
            }

            var full = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(_data)
            };
            full.Content.Headers.ContentLength = _data.Length;
            return Task.FromResult(full);
        }
    }
}
