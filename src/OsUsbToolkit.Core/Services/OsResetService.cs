using System.Diagnostics;
using System.Management;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

/// <summary>
/// Provides fully automated Windows 10/11 Push-Button Reset (Factory Reset) capabilities:
/// 1. Preflight checks (Admin, WinRE, MDM_RemoteWipe WMI bridge, AC power, free disk space)
/// 2. Zero-touch post-reset OOBE automation via Push-Button Reset Extensibility (C:\Recovery\OEM\ResetConfig.xml)
/// 3. Unattended trigger via official Windows MDM_RemoteWipe CIM/WMI bridge executed under NT AUTHORITY\SYSTEM
/// </summary>
public class OsResetService
{
    public const string DefaultOemRecoveryDir = @"C:\Recovery\OEM";
    public const double MinimumRecommendedFreeGb = 10.0;
    private const string ScheduledTaskName = "OsUsbToolkit_AutoFactoryReset";

    public static string GetMdmWipeMethodName(OsResetMode mode) => mode switch
    {
        OsResetMode.RemoveEverything => "doWipeMethod",
        OsResetMode.RemoveEverythingCleanDrive => "doWipeProtectedMethod",
        OsResetMode.KeepMyFiles => "doWipePersistUserDataMethod",
        _ => "doWipeMethod"
    };

    public static string GetModeDisplayName(OsResetMode mode) => mode switch
    {
        OsResetMode.RemoveEverything => "Xóa toàn bộ — Đưa HĐH về mặc định xuất xưởng",
        OsResetMode.RemoveEverythingCleanDrive => "Xóa toàn bộ + Làm sạch ổ đĩa (Chống khôi phục)",
        OsResetMode.KeepMyFiles => "Giữ lại tệp cá nhân — Cài lại Windows & xóa ứng dụng",
        _ => "Xóa toàn bộ"
    };

    public async Task<OsResetPreflightReport> RunPreflightCheckAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var report = new OsResetPreflightReport();

            // 1. Administrator check
            report.IsAdministrator = CheckIsAdministrator();
            if (!report.IsAdministrator)
            {
                report.Blockers.Add("Ứng dụng cần quyền Administrator để kích hoạt thiết lập lại hệ điều hành tự động.");
            }

            // 2. Windows version check (Windows 10 build 17763+ / Windows 11)
            var osVersion = Environment.OSVersion.Version;
            bool isWin11 = osVersion.Major >= 10 && osVersion.Build >= 22000;
            report.IsSupportedWindows = osVersion.Major >= 10 && osVersion.Build >= 14393;
            report.WindowsVersionText = osVersion.Major >= 10
                ? $"{(isWin11 ? "Windows 11" : "Windows 10")} (Build {osVersion.Build})"
                : $"Windows {osVersion.Major}.{osVersion.Minor} (Build {osVersion.Build})";

            if (!report.IsSupportedWindows)
            {
                report.Blockers.Add($"Hệ điều hành hiện tại ({report.WindowsVersionText}) không hỗ trợ cơ chế tự động MDM_RemoteWipe (yêu cầu Windows 10/11).");
            }

            // 3. System drive free space
            try
            {
                var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
                var drive = new DriveInfo(sysRoot);
                report.SystemDriveFreeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                report.HasEnoughFreeSpace = report.SystemDriveFreeGb >= MinimumRecommendedFreeGb;
                if (!report.HasEnoughFreeSpace)
                {
                    report.Blockers.Add($"Ổ hệ thống ({sysRoot}) chỉ còn {report.SystemDriveFreeGb:F1} GB trống. Cần tối thiểu {MinimumRecommendedFreeGb:F0} GB để Windows giải nén và thiết lập lại.");
                }
            }
            catch (Exception ex)
            {
                report.Warnings.Add($"Không thể kiểm tra dung lượng ổ hệ thống: {ex.Message}");
                report.HasEnoughFreeSpace = true;
            }

            // 4. WinRE status via reagentc /info
            ct.ThrowIfCancellationRequested();
            var (reExit, reOut, reErr) = RunProcess("reagentc.exe", "/info", timeoutMs: 15000);
            var combinedRe = string.IsNullOrWhiteSpace(reOut) ? reErr : reOut;
            var (isEnabled, winReLoc) = ParseReagentcInfo(combinedRe);
            report.IsWinReEnabled = isEnabled;
            report.WinReLocation = winReLoc;
            report.WinReStatusText = isEnabled
                ? (string.IsNullOrWhiteSpace(winReLoc) ? "Đã bật (Enabled)" : $"Đã bật ({winReLoc})")
                : (reExit != 0 && !report.IsAdministrator
                    ? "Cần quyền Admin để kiểm tra WinRE"
                    : "Đang tắt (Disabled) — Cần bật WinRE");

            if (!report.IsWinReEnabled)
            {
                if (report.IsAdministrator)
                {
                    report.Blockers.Add("Windows Recovery Environment (WinRE) đang tắt. Hãy bấm nút 'Bật WinRE tự động' trước khi tiến hành.");
                }
                else
                {
                    report.Warnings.Add("Không thể xác minh trạng thái WinRE khi chưa có quyền Administrator.");
                }
            }

            // 5. MDM_RemoteWipe WMI namespace availability
            ct.ThrowIfCancellationRequested();
            var (mdmAvailable, mdmText) = CheckMdmRemoteWipeAvailability();
            report.IsMdmWipeSupported = mdmAvailable;
            report.MdmWipeStatusText = mdmText;
            if (!mdmAvailable)
            {
                report.Blockers.Add("Không tìm thấy giao diện MDM_RemoteWipe trên bản Windows này. Bạn vẫn có thể dùng nút mở trình hướng dẫn Reset của Windows (thủ công).");
            }

            // 6. AC Power check (warn if laptop on battery)
            var (onAc, powerText) = CheckAcPowerStatus();
            report.IsOnAcPower = onAc;
            report.PowerStatusText = powerText;
            if (!onAc)
            {
                report.Warnings.Add("Máy đang dùng pin (chưa cắm sạc). Khuyến nghị cắm nguồn điện AC trước khi thiết lập lại HĐH để tránh tắt nguồn giữa chừng.");
            }

            // 7. Check if OEM automation scripts are already staged
            var oemResetConfig = Path.Combine(DefaultOemRecoveryDir, "ResetConfig.xml");
            var oemAutoUnattend = Path.Combine(DefaultOemRecoveryDir, "AutoOobeUnattend.xml");
            report.HasStagedOemAutomation = File.Exists(oemResetConfig) && File.Exists(oemAutoUnattend);

            return report;
        }, ct);
    }

    public static (bool IsEnabled, string Location) ParseReagentcInfo(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return (false, string.Empty);
        }

        // Works across English ("Windows RE status: Enabled") and localized outputs containing "Enabled"
        bool isEnabled = Regex.IsMatch(output, @"Windows RE status\s*:\s*Enabled", RegexOptions.IgnoreCase)
            || Regex.IsMatch(output, @":\s*Enabled\b", RegexOptions.IgnoreCase);

        string location = string.Empty;
        var locMatch = Regex.Match(output, @"Windows RE location\s*:\s*(.+)", RegexOptions.IgnoreCase);
        if (locMatch.Success)
        {
            location = locMatch.Groups[1].Value.Trim();
        }

        return (isEnabled, location);
    }

    public async Task<(bool Success, string Output)> EnableWinReAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var (exitCode, stdout, stderr) = RunProcess("reagentc.exe", "/enable", timeoutMs: 30000);
            var combined = string.Join(Environment.NewLine, new[] { stdout, stderr }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
            return (exitCode == 0, string.IsNullOrWhiteSpace(combined) ? $"Exit code: {exitCode}" : combined);
        }, ct);
    }

    /// <summary>
    /// Generates C:\Recovery\OEM\ResetConfig.xml so WinRE automatically applies our post-reset OOBE unattend file
    /// immediately after the OS image is restored.
    /// </summary>
    public string GenerateResetConfigXml()
    {
        return """
<?xml version="1.0" encoding="utf-8"?>
<Reset>
  <Run Phase="BasicReset_AfterImageApply">
    <Path>ApplyAutoOobe.cmd</Path>
    <Duration>2</Duration>
  </Run>
  <Run Phase="FactoryReset_AfterImageApply">
    <Path>ApplyAutoOobe.cmd</Path>
    <Duration>2</Duration>
  </Run>
</Reset>
""";
    }

    /// <summary>
    /// Generates ApplyAutoOobe.cmd executed by WinRE during AfterImageApply.
    /// Uses %~d0 (the drive letter where \Recovery\OEM resides) to locate the target Windows volume reliably in WinRE.
    /// </summary>
    public string GenerateApplyAutoOobeScript()
    {
        return """
@echo off
REM =====================================================================
REM OS USB Toolkit - Post-Reset Zero-Touch OOBE Injector (WinRE Hook)
REM Executed automatically by Push-Button Reset (AfterImageApply)
REM =====================================================================
setlocal EnableDelayedExpansion

set "SCRIPT_DIR=%~dp0"
set "TARGET_DRIVE=%~d0"

if not exist "%TARGET_DRIVE%\Windows\System32" (
    for %%d in (C D E F G H I J K L M N O P Q R S T U V W X Y Z) do (
        if /I not "%%d"=="X" (
            if exist "%%d:\Windows\System32\ntoskrnl.exe" (
                set "TARGET_DRIVE=%%d:"
                goto :FOUND_OS
            )
        )
    )
)

:FOUND_OS
if not exist "%TARGET_DRIVE%\Windows\Panther" mkdir "%TARGET_DRIVE%\Windows\Panther"
if exist "%SCRIPT_DIR%AutoOobeUnattend.xml" (
    copy /Y "%SCRIPT_DIR%AutoOobeUnattend.xml" "%TARGET_DRIVE%\Windows\Panther\Unattend.xml" >nul
)

if not exist "%TARGET_DRIVE%\Windows\Setup\Scripts" mkdir "%TARGET_DRIVE%\Windows\Setup\Scripts"
if exist "%SCRIPT_DIR%SetupComplete.cmd" (
    copy /Y "%SCRIPT_DIR%SetupComplete.cmd" "%TARGET_DRIVE%\Windows\Setup\Scripts\SetupComplete.cmd" >nul
)

exit /b 0
""";
    }

    /// <summary>
    /// Generates a valid Windows Unattend XML tailored for post-reset zero-touch OOBE completion.
    /// </summary>
    public string GeneratePostResetUnattendXml(OsResetOptions options)
    {
        var sb = new StringBuilder();
        var accountName = SanitizeAccountName(options.LocalAccountName);
        var password = options.LocalAccountPassword ?? string.Empty;
        var timeZone = string.IsNullOrWhiteSpace(options.TimeZone) ? "SE Asia Standard Time" : options.TimeZone.Trim();
        var locale = string.IsNullOrWhiteSpace(options.UiLocale) ? "en-US" : options.UiLocale.Trim();
        var computerName = SanitizeComputerName(options.ComputerName);

        sb.AppendLine(@"<?xml version=""1.0"" encoding=""utf-8""?>");
        sb.AppendLine(@"<unattend xmlns=""urn:schemas-microsoft-com:unattend"">");

        // Phase 1: specialize
        sb.AppendLine(@"  <settings pass=""specialize"">");
        sb.AppendLine(@"    <component name=""Microsoft-Windows-Shell-Setup"" processorArchitecture=""amd64"" publicKeyToken=""31bf3856ad364e35"" language=""neutral"" versionScope=""nonSxS"" xmlns:wcm=""http://schemas.microsoft.com/WMIConfig/2002/State"">");
        if (!string.IsNullOrWhiteSpace(computerName))
        {
            sb.AppendLine($"      <ComputerName>{XmlEscape(computerName)}</ComputerName>");
        }
        sb.AppendLine($"      <TimeZone>{XmlEscape(timeZone)}</TimeZone>");
        sb.AppendLine(@"    </component>");

        if (options.BypassMicrosoftAccount)
        {
            sb.AppendLine(@"    <component name=""Microsoft-Windows-Deployment"" processorArchitecture=""amd64"" publicKeyToken=""31bf3856ad364e35"" language=""neutral"" versionScope=""nonSxS"" xmlns:wcm=""http://schemas.microsoft.com/WMIConfig/2002/State"">");
            sb.AppendLine(@"      <RunSynchronous>");
            sb.AppendLine(@"        <RunSynchronousCommand wcm:action=""add"">");
            sb.AppendLine(@"          <Order>1</Order>");
            sb.AppendLine(@"          <Path>reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OOBE /v BypassNRO /t REG_DWORD /d 1 /f</Path>");
            sb.AppendLine(@"          <Description>Allow offline local account creation in OOBE</Description>");
            sb.AppendLine(@"        </RunSynchronousCommand>");
            sb.AppendLine(@"      </RunSynchronous>");
            sb.AppendLine(@"    </component>");
        }
        sb.AppendLine(@"  </settings>");

        // Phase 2: oobeSystem
        sb.AppendLine(@"  <settings pass=""oobeSystem"">");
        sb.AppendLine(@"    <component name=""Microsoft-Windows-International-Core"" processorArchitecture=""amd64"" publicKeyToken=""31bf3856ad364e35"" language=""neutral"" versionScope=""nonSxS"" xmlns:wcm=""http://schemas.microsoft.com/WMIConfig/2002/State"">");
        sb.AppendLine($"      <InputLocale>{XmlEscape(locale)}</InputLocale>");
        sb.AppendLine($"      <SystemLocale>{XmlEscape(locale)}</SystemLocale>");
        sb.AppendLine($"      <UILanguage>{XmlEscape(locale)}</UILanguage>");
        sb.AppendLine($"      <UserLocale>{XmlEscape(locale)}</UserLocale>");
        sb.AppendLine(@"    </component>");

        sb.AppendLine(@"    <component name=""Microsoft-Windows-Shell-Setup"" processorArchitecture=""amd64"" publicKeyToken=""31bf3856ad364e35"" language=""neutral"" versionScope=""nonSxS"" xmlns:wcm=""http://schemas.microsoft.com/WMIConfig/2002/State"">");
        sb.AppendLine(@"      <OOBE>");
        sb.AppendLine(@"        <HideEULAPage>true</HideEULAPage>");
        sb.AppendLine(@"        <HideLocalAccountScreen>true</HideLocalAccountScreen>");
        sb.AppendLine(@"        <HideOEMRegistrationScreen>true</HideOEMRegistrationScreen>");
        sb.AppendLine(@"        <HideOnlineAccountScreens>true</HideOnlineAccountScreens>");
        sb.AppendLine(@"        <HideWirelessSetupInOOBE>true</HideWirelessSetupInOOBE>");
        sb.AppendLine(@"        <ProtectYourPC>3</ProtectYourPC>");
        sb.AppendLine(@"        <SkipMachineOOBE>true</SkipMachineOOBE>");
        sb.AppendLine(@"        <SkipUserOOBE>true</SkipUserOOBE>");
        sb.AppendLine(@"      </OOBE>");

        // Create local Admin account and AutoLogon only on RemoveEverything modes (KeepMyFiles preserves existing accounts)
        if (options.Mode != OsResetMode.KeepMyFiles)
        {
            sb.AppendLine(@"      <UserAccounts>");
            sb.AppendLine(@"        <LocalAccounts>");
            sb.AppendLine(@"          <LocalAccount wcm:action=""add"">");
            sb.AppendLine($"            <Name>{XmlEscape(accountName)}</Name>");
            sb.AppendLine($"            <DisplayName>{XmlEscape(accountName)}</DisplayName>");
            sb.AppendLine(@"            <Group>Administrators</Group>");
            sb.AppendLine(@"            <Password>");
            sb.AppendLine($"              <Value>{XmlEscape(password)}</Value>");
            sb.AppendLine(@"              <PlainText>true</PlainText>");
            sb.AppendLine(@"            </Password>");
            sb.AppendLine(@"          </LocalAccount>");
            sb.AppendLine(@"        </LocalAccounts>");
            sb.AppendLine(@"      </UserAccounts>");

            sb.AppendLine(@"      <AutoLogon>");
            sb.AppendLine(@"        <Enabled>true</Enabled>");
            sb.AppendLine(@"        <LogonCount>1</LogonCount>");
            sb.AppendLine($"        <Username>{XmlEscape(accountName)}</Username>");
            sb.AppendLine(@"        <Password>");
            sb.AppendLine($"          <Value>{XmlEscape(password)}</Value>");
            sb.AppendLine(@"          <PlainText>true</PlainText>");
            sb.AppendLine(@"        </Password>");
            sb.AppendLine(@"      </AutoLogon>");
        }

        if (options.AutoLaunchPostInstallToolkit)
        {
            sb.AppendLine(@"      <FirstLogonCommands>");
            sb.AppendLine(@"        <SynchronousCommand wcm:action=""add"">");
            sb.AppendLine(@"          <Order>1</Order>");
            sb.AppendLine(@"          <Description>Launch OS USB Toolkit Post-Install Assistant if USB is connected</Description>");
            sb.AppendLine(@"          <CommandLine>cmd.exe /c for %i in (C D E F G H I J K L M N O P Q R S T U V W X Y Z) do if exist %i:\OSUSB_Tools\OSUSB_MARKER.json start &quot;&quot; &quot;%i:\OSUSB_Tools\OsUsbToolkit.exe&quot; --mode=postinstall</CommandLine>");
            sb.AppendLine(@"          <RequiresUserInput>false</RequiresUserInput>");
            sb.AppendLine(@"        </SynchronousCommand>");
            sb.AppendLine(@"      </FirstLogonCommands>");
        }

        sb.AppendLine(@"    </component>");
        sb.AppendLine(@"  </settings>");
        sb.AppendLine(@"</unattend>");
        return sb.ToString();
    }

    /// <summary>
    /// Generates SetupComplete.cmd that runs after Windows setup completes, optionally cleaning up
    /// temporary OEM hook files and registering Post-Install launch if toolkit USB is attached.
    /// </summary>
    public string GeneratePostResetSetupCompleteCmd(OsResetOptions options)
    {
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("REM =====================================================================");
        sb.AppendLine("REM OS USB Toolkit - Post-Reset SetupComplete Script");
        sb.AppendLine("REM =====================================================================");
        sb.AppendLine("setlocal EnableDelayedExpansion");
        sb.AppendLine();

        if (options.CleanUpOemFilesAfterSetup)
        {
            sb.AppendLine("REM Remove temporary OS USB Toolkit auto-reset OEM hooks so future manual resets stay clean");
            sb.AppendLine(@"if exist ""%SystemDrive%\Recovery\OEM\AutoOobeUnattend.xml"" del /F /Q ""%SystemDrive%\Recovery\OEM\AutoOobeUnattend.xml"" >nul 2>&1");
            sb.AppendLine(@"if exist ""%SystemDrive%\Recovery\OEM\ApplyAutoOobe.cmd"" del /F /Q ""%SystemDrive%\Recovery\OEM\ApplyAutoOobe.cmd"" >nul 2>&1");
            sb.AppendLine(@"if exist ""%SystemDrive%\Recovery\OEM\SetupComplete.cmd"" del /F /Q ""%SystemDrive%\Recovery\OEM\SetupComplete.cmd"" >nul 2>&1");
            sb.AppendLine(@"if exist ""%SystemDrive%\Recovery\OEM\ResetConfig.xml.osusb.bak"" (");
            sb.AppendLine(@"    move /Y ""%SystemDrive%\Recovery\OEM\ResetConfig.xml.osusb.bak"" ""%SystemDrive%\Recovery\OEM\ResetConfig.xml"" >nul 2>&1");
            sb.AppendLine(@") else (");
            sb.AppendLine(@"    if exist ""%SystemDrive%\Recovery\OEM\ResetConfig.xml"" del /F /Q ""%SystemDrive%\Recovery\OEM\ResetConfig.xml"" >nul 2>&1");
            sb.AppendLine(@")");
            sb.AppendLine();
        }

        if (options.AutoLaunchPostInstallToolkit)
        {
            sb.AppendLine("for %%d in (C D E F G H I J K L M N O P Q R S T U V W X Y Z) do (");
            sb.AppendLine(@"    if exist ""%%d:\OSUSB_Tools\OSUSB_MARKER.json"" (");
            sb.AppendLine(@"        reg add ""HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"" /v ""OsUsbToolkitPostInstall"" /t REG_SZ /d ""\""%%d:\OSUSB_Tools\OsUsbToolkit.exe\"" --mode=postinstall"" /f >nul 2>&1");
            sb.AppendLine("        goto :DONE");
            sb.AppendLine("    )");
            sb.AppendLine(")");
            sb.AppendLine(":DONE");
        }

        sb.AppendLine("endlocal");
        sb.AppendLine("exit /b 0");
        return sb.ToString();
    }

    /// <summary>
    /// Generates the PowerShell script that invokes the official Windows MDM_RemoteWipe WMI bridge
    /// under NT AUTHORITY\SYSTEM to trigger an immediate, zero-click Push-Button Reset.
    /// </summary>
    public string GenerateRemoteWipeTriggerScript(OsResetMode mode, string logPath)
    {
        var methodName = GetMdmWipeMethodName(mode);
        var escapedLog = logPath.Replace("'", "''");
        return $$"""
$ErrorActionPreference = 'Stop'
$logPath = '{{escapedLog}}'
try {
    "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] Invoking MDM_RemoteWipe::{{methodName}}..." | Out-File -FilePath $logPath -Encoding UTF8 -Append
    $namespaceName = 'root\cimv2\mdm\dmmap'
    $className = 'MDM_RemoteWipe'
    $methodName = '{{methodName}}'

    $session = New-CimSession
    $params = New-Object Microsoft.Management.Infrastructure.CimMethodParametersCollection
    $param = [Microsoft.Management.Infrastructure.CimMethodParameter]::Create('param', '', 'String', 'In')
    $params.Add($param)

    $instance = Get-CimInstance -Namespace $namespaceName -ClassName $className -Filter "ParentID='./Vendor/MSFT' and InstanceID='RemoteWipe'"
    if ($null -eq $instance) {
        throw 'MDM_RemoteWipe instance not found in root\cimv2\mdm\dmmap.'
    }

    $result = $session.InvokeMethod($namespaceName, $instance, $methodName, $params)
    "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] ReturnValue=$($result.ReturnValue)" | Out-File -FilePath $logPath -Encoding UTF8 -Append
    if ($result.ReturnValue -ne 0) {
        exit ([int]$result.ReturnValue)
    }
    exit 0
}
catch {
    "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] ERROR: $($_.Exception.Message)" | Out-File -FilePath $logPath -Encoding UTF8 -Append
    exit 1
}
""";
    }

    /// <summary>
    /// Stages Push-Button Reset extensibility files into C:\Recovery\OEM (or custom directory for testing).
    /// </summary>
    public OsResetStagingResult StagePostResetAutomation(OsResetOptions options, string? oemDirectory = null)
    {
        var targetDir = string.IsNullOrWhiteSpace(oemDirectory) ? DefaultOemRecoveryDir : oemDirectory;
        Directory.CreateDirectory(targetDir);

        var resetConfigPath = Path.Combine(targetDir, "ResetConfig.xml");
        var backupPath = Path.Combine(targetDir, "ResetConfig.xml.osusb.bak");
        bool backedUp = false;

        if (File.Exists(resetConfigPath) && !File.Exists(backupPath))
        {
            var existingContent = File.ReadAllText(resetConfigPath);
            if (!existingContent.Contains("ApplyAutoOobe.cmd", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(resetConfigPath, backupPath, overwrite: false);
                backedUp = true;
            }
        }

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var applyScriptPath = Path.Combine(targetDir, "ApplyAutoOobe.cmd");
        var unattendPath = Path.Combine(targetDir, "AutoOobeUnattend.xml");
        var setupCompletePath = Path.Combine(targetDir, "SetupComplete.cmd");

        File.WriteAllText(resetConfigPath, GenerateResetConfigXml(), utf8NoBom);
        File.WriteAllText(applyScriptPath, GenerateApplyAutoOobeScript(), utf8NoBom);
        File.WriteAllText(unattendPath, GeneratePostResetUnattendXml(options), utf8NoBom);
        File.WriteAllText(setupCompletePath, GeneratePostResetSetupCompleteCmd(options), utf8NoBom);

        return new OsResetStagingResult
        {
            OemDirectory = targetDir,
            ResetConfigPath = resetConfigPath,
            ApplyScriptPath = applyScriptPath,
            UnattendPath = unattendPath,
            SetupCompletePath = setupCompletePath,
            BackedUpExistingResetConfig = backedUp
        };
    }

    /// <summary>
    /// Removes previously staged OS USB Toolkit auto-reset files from C:\Recovery\OEM and restores OEM ResetConfig.xml if backed up.
    /// </summary>
    public bool CleanupStagedAutomation(string? oemDirectory = null)
    {
        var targetDir = string.IsNullOrWhiteSpace(oemDirectory) ? DefaultOemRecoveryDir : oemDirectory;
        if (!Directory.Exists(targetDir)) return false;

        bool removedAny = false;
        foreach (var file in new[] { "AutoOobeUnattend.xml", "ApplyAutoOobe.cmd", "SetupComplete.cmd" })
        {
            var p = Path.Combine(targetDir, file);
            if (File.Exists(p))
            {
                File.Delete(p);
                removedAny = true;
            }
        }

        var resetConfigPath = Path.Combine(targetDir, "ResetConfig.xml");
        var backupPath = Path.Combine(targetDir, "ResetConfig.xml.osusb.bak");

        if (File.Exists(backupPath))
        {
            File.Move(backupPath, resetConfigPath, overwrite: true);
            removedAny = true;
        }
        else if (File.Exists(resetConfigPath))
        {
            var content = File.ReadAllText(resetConfigPath);
            if (content.Contains("ApplyAutoOobe.cmd", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(resetConfigPath);
                removedAny = true;
            }
        }

        return removedAny;
    }

    /// <summary>
    /// Executes the full automated OS reset workflow:
    /// 1. Stages post-reset OOBE automation scripts (if enabled)
    /// 2. Creates a one-shot SYSTEM scheduled task invoking MDM_RemoteWipe
    /// 3. Runs the task immediately — Windows restarts into WinRE and resets unattended
    /// </summary>
    public async Task<(bool Success, string Message)> ExecuteAutomatedResetAsync(
        OsResetOptions options,
        IProgress<string>? logProgress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            if (!CheckIsAdministrator())
            {
                return (false, "Cần chạy ứng dụng với quyền Administrator để thực hiện thiết lập lại hệ điều hành tự động.");
            }

            if (options.AutomateOobe)
            {
                logProgress?.Report("Đang tạo kịch bản tự động hoàn tất OOBE trong C:\\Recovery\\OEM...");
                var staged = StagePostResetAutomation(options);
                logProgress?.Report($"Đã ghi ResetConfig.xml, ApplyAutoOobe.cmd và AutoOobeUnattend.xml tại {staged.OemDirectory}.");
                if (staged.BackedUpExistingResetConfig)
                {
                    logProgress?.Report("Đã sao lưu tệp ResetConfig.xml gốc của hãng sang ResetConfig.xml.osusb.bak.");
                }
            }
            else
            {
                CleanupStagedAutomation();
                logProgress?.Report("Chế độ tự động OOBE đang tắt — Windows sẽ hiển thị màn hình thiết lập mặc định sau khi Reset.");
            }

            ct.ThrowIfCancellationRequested();

            var workDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OsUsbToolkit", "AutoReset");
            Directory.CreateDirectory(workDir);

            var scriptPath = Path.Combine(workDir, "trigger_remote_wipe.ps1");
            var logPath = Path.Combine(workDir, "trigger_remote_wipe.log");
            if (File.Exists(logPath)) File.Delete(logPath);

            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            File.WriteAllText(scriptPath, GenerateRemoteWipeTriggerScript(options.Mode, logPath), utf8NoBom);

            var methodName = GetMdmWipeMethodName(options.Mode);
            logProgress?.Report($"Đang đăng ký tác vụ hệ thống (NT AUTHORITY\\SYSTEM) để kích hoạt MDM_RemoteWipe::{methodName}...");

            // Delete stale task if present
            RunProcess("schtasks.exe", $"/Delete /TN \"{ScheduledTaskName}\" /F", timeoutMs: 10000);

            var taskCmd = $"powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\"";
            var createArgs = $"/Create /TN \"{ScheduledTaskName}\" /SC ONCE /ST 00:00 /RU \"NT AUTHORITY\\SYSTEM\" /RL HIGHEST /F /TR \"{taskCmd.Replace("\"", "\\\"")}\"";
            var (createExit, createOut, createErr) = RunProcess("schtasks.exe", createArgs, timeoutMs: 15000);
            if (createExit != 0)
            {
                var err = string.IsNullOrWhiteSpace(createErr) ? createOut : createErr;
                return (false, $"Không thể tạo tác vụ SYSTEM ({createExit}): {err}");
            }

            logProgress?.Report("Đang gửi lệnh kích hoạt thiết lập lại HĐH tự động tới Windows...");
            var (runExit, runOut, runErr) = RunProcess("schtasks.exe", $"/Run /TN \"{ScheduledTaskName}\"", timeoutMs: 15000);
            if (runExit != 0)
            {
                RunProcess("schtasks.exe", $"/Delete /TN \"{ScheduledTaskName}\" /F", timeoutMs: 10000);
                var err = string.IsNullOrWhiteSpace(runErr) ? runOut : runErr;
                return (false, $"Không thể khởi chạy tác vụ SYSTEM ({runExit}): {err}");
            }

            // Wait briefly for the PowerShell CIM call to write its log & return value
            for (int i = 0; i < 12; i++)
            {
                Thread.Sleep(500);
                if (File.Exists(logPath))
                {
                    var text = File.ReadAllText(logPath);
                    if (text.Contains("ReturnValue=0", StringComparison.OrdinalIgnoreCase))
                    {
                        RunProcess("schtasks.exe", $"/Delete /TN \"{ScheduledTaskName}\" /F", timeoutMs: 10000);
                        logProgress?.Report("Windows đã tiếp nhận lệnh thiết lập lại tự động (ReturnValue=0). Máy sẽ tự khởi động lại trong giây lát!");
                        return (true, "Đã kích hoạt thiết lập lại hệ điều hành tự động thành công. Windows sẽ tự động khởi động lại vào WinRE và hoàn tất toàn bộ quá trình.");
                    }
                    if (text.Contains("ERROR:", StringComparison.OrdinalIgnoreCase) || text.Contains("ReturnValue=", StringComparison.OrdinalIgnoreCase))
                    {
                        RunProcess("schtasks.exe", $"/Delete /TN \"{ScheduledTaskName}\" /F", timeoutMs: 10000);
                        return (false, $"Windows từ chối lệnh MDM_RemoteWipe:\n{text.Trim()}");
                    }
                }
            }

            RunProcess("schtasks.exe", $"/Delete /TN \"{ScheduledTaskName}\" /F", timeoutMs: 10000);
            var finalLog = File.Exists(logPath) ? File.ReadAllText(logPath).Trim() : string.Empty;
            if (!string.IsNullOrWhiteSpace(finalLog))
            {
                logProgress?.Report(finalLog);
            }

            return (true, "Đã gửi lệnh thiết lập lại hệ điều hành tới Windows. Nếu máy không tự khởi động lại sau 30 giây, hãy kiểm tra nhật ký hoặc dùng trình hướng dẫn Windows Reset.");
        }, ct);
    }

    /// <summary>
    /// Fallback: launches the native Windows Push-Button Reset wizard (systemreset -factoryreset).
    /// </summary>
    public (bool Success, string Message) LaunchNativeSystemResetWizard()
    {
        try
        {
            var sysResetPath = Path.Combine(Environment.SystemDirectory, "systemreset.exe");
            Process.Start(new ProcessStartInfo
            {
                FileName = File.Exists(sysResetPath) ? sysResetPath : "systemreset.exe",
                Arguments = "-factoryreset",
                UseShellExecute = true
            });
            return (true, "Đã mở trình hướng dẫn Reset this PC của Windows.");
        }
        catch (Exception ex)
        {
            return (false, $"Không thể mở systemreset.exe: {ex.Message}");
        }
    }

    public static string SanitizeAccountName(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "Admin";
        var cleaned = Regex.Replace(input.Trim(), @"[\\/:*?""<>|@=+;,\[\]]", "");
        if (string.IsNullOrWhiteSpace(cleaned)) return "Admin";
        return cleaned.Length > 20 ? cleaned[..20] : cleaned;
    }

    public static string SanitizeComputerName(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var cleaned = Regex.Replace(input.Trim(), @"[^a-zA-Z0-9\-]", "");
        cleaned = cleaned.Trim('-');
        if (string.IsNullOrWhiteSpace(cleaned)) return string.Empty;
        return cleaned.Length > 15 ? cleaned[..15] : cleaned;
    }

    private static string XmlEscape(string value) => SecurityElement.Escape(value) ?? string.Empty;

    private static bool CheckIsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static (bool Available, string StatusText) CheckMdmRemoteWipeAvailability()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\cimv2\mdm\dmmap");
            scope.Connect();
            using var cls = new ManagementClass(scope, new ManagementPath("MDM_RemoteWipe"), new ObjectGetOptions());
            cls.Get();
            return (true, "Sẵn sàng (root\\cimv2\\mdm\\dmmap)");
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied)
        {
            // Namespace exists, just requires SYSTEM/Admin to query instances
            return (true, "Có sẵn (yêu cầu quyền SYSTEM khi thực thi)");
        }
        catch (Exception ex)
        {
            return (false, $"Không khả dụng ({ex.Message})");
        }
    }

    private static (bool OnAcPower, string StatusText) CheckAcPowerStatus()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT BatteryStatus, EstimatedChargeRemaining FROM Win32_Battery");
            using var results = searcher.Get();
            bool hasBattery = false;
            foreach (ManagementObject obj in results)
            {
                hasBattery = true;
                var status = Convert.ToInt32(obj["BatteryStatus"] ?? 0);
                var charge = Convert.ToInt32(obj["EstimatedChargeRemaining"] ?? 0);
                // BatteryStatus == 2 means AC power connected (charging or plugged in), 6/7/8/9 are charging states
                bool onAc = status is 2 or 6 or 7 or 8 or 9;
                return onAc
                    ? (true, $"Đã cắm sạc AC (Pin {charge}%)")
                    : (false, $"Đang dùng pin ({charge}% — chưa cắm sạc)");
            }

            if (!hasBattery)
            {
                return (true, "Máy bàn / Nguồn điện AC");
            }
        }
        catch
        {
            // Ignore WMI battery errors on VMs/desktops
        }

        return (true, "Nguồn điện AC");
    }

    private static (int ExitCode, string StdOut, string StdErr) RunProcess(string fileName, string arguments, int timeoutMs = 15000)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            proc.Start();
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(); } catch { }
                return (-1, stdout, "Quá thời gian chờ tiến trình.");
            }
            return (proc.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, ex.Message);
        }
    }
}
