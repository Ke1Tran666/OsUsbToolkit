using System.IO.Compression;
using System.Text;

namespace OsUsbToolkit.Core.Services;

public class UnattendGeneratorService
{
    public string GenerateWindowsUnattendXml(bool bypassWin11Requirements, bool enablePostInstallHook = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine(@"<?xml version=""1.0"" encoding=""utf-8""?>");
        sb.AppendLine(@"<unattend xmlns=""urn:schemas-microsoft-com:unattend"">");

        // Phase 1: windowsPE (Bypass checks if requested)
        if (bypassWin11Requirements)
        {
            sb.AppendLine(@"  <settings pass=""windowsPE"">");
            sb.AppendLine(@"    <component name=""Microsoft-Windows-Setup"" processorArchitecture=""amd64"" publicKeyToken=""31bf3856ad364e35"" language=""neutral"" versionScope=""nonSxS"" xmlns:wcm=""http://schemas.microsoft.com/WMIConfig/2002/State"">");
            sb.AppendLine(@"      <RunSynchronous>");
            sb.AppendLine(@"        <RunSynchronousCommand wcm:action=""add"">");
            sb.AppendLine(@"          <Order>1</Order>");
            sb.AppendLine(@"          <Path>reg add HKLM\SYSTEM\Setup\LabConfig /v BypassTPMCheck /t REG_DWORD /d 1 /f</Path>");
            sb.AppendLine(@"          <Description>Bypass TPM 2.0 Check</Description>");
            sb.AppendLine(@"        </RunSynchronousCommand>");
            sb.AppendLine(@"        <RunSynchronousCommand wcm:action=""add"">");
            sb.AppendLine(@"          <Order>2</Order>");
            sb.AppendLine(@"          <Path>reg add HKLM\SYSTEM\Setup\LabConfig /v BypassSecureBootCheck /t REG_DWORD /d 1 /f</Path>");
            sb.AppendLine(@"          <Description>Bypass Secure Boot Check</Description>");
            sb.AppendLine(@"        </RunSynchronousCommand>");
            sb.AppendLine(@"        <RunSynchronousCommand wcm:action=""add"">");
            sb.AppendLine(@"          <Order>3</Order>");
            sb.AppendLine(@"          <Path>reg add HKLM\SYSTEM\Setup\LabConfig /v BypassRAMCheck /t REG_DWORD /d 1 /f</Path>");
            sb.AppendLine(@"          <Description>Bypass RAM Check</Description>");
            sb.AppendLine(@"        </RunSynchronousCommand>");
            sb.AppendLine(@"        <RunSynchronousCommand wcm:action=""add"">");
            sb.AppendLine(@"          <Order>4</Order>");
            sb.AppendLine(@"          <Path>reg add HKLM\SYSTEM\Setup\LabConfig /v BypassStorageCheck /t REG_DWORD /d 1 /f</Path>");
            sb.AppendLine(@"          <Description>Bypass Storage Check</Description>");
            sb.AppendLine(@"        </RunSynchronousCommand>");
            sb.AppendLine(@"        <RunSynchronousCommand wcm:action=""add"">");
            sb.AppendLine(@"          <Order>5</Order>");
            sb.AppendLine(@"          <Path>reg add HKLM\SYSTEM\Setup\LabConfig /v BypassCPUCheck /t REG_DWORD /d 1 /f</Path>");
            sb.AppendLine(@"          <Description>Bypass CPU Check</Description>");
            sb.AppendLine(@"        </RunSynchronousCommand>");
            sb.AppendLine(@"      </RunSynchronous>");
            sb.AppendLine(@"    </component>");
            sb.AppendLine(@"  </settings>");
        }

        // Phase 2: specialize (allow local account without forced internet on Win11)
        sb.AppendLine(@"  <settings pass=""specialize"">");
        sb.AppendLine(@"    <component name=""Microsoft-Windows-Deployment"" processorArchitecture=""amd64"" publicKeyToken=""31bf3856ad364e35"" language=""neutral"" versionScope=""nonSxS"" xmlns:wcm=""http://schemas.microsoft.com/WMIConfig/2002/State"">");
        sb.AppendLine(@"      <RunSynchronous>");
        sb.AppendLine(@"        <RunSynchronousCommand wcm:action=""add"">");
        sb.AppendLine(@"          <Order>1</Order>");
        sb.AppendLine(@"          <Path>reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OOBE /v BypassNRO /t REG_DWORD /d 1 /f</Path>");
        sb.AppendLine(@"          <Description>Allow offline local account creation in OOBE</Description>");
        sb.AppendLine(@"        </RunSynchronousCommand>");
        sb.AppendLine(@"      </RunSynchronous>");
        sb.AppendLine(@"    </component>");
        sb.AppendLine(@"  </settings>");

        // Phase 3: oobeSystem (Hook post-install launcher on first user logon)
        if (enablePostInstallHook)
        {
            sb.AppendLine(@"  <settings pass=""oobeSystem"">");
            sb.AppendLine(@"    <component name=""Microsoft-Windows-Shell-Setup"" processorArchitecture=""amd64"" publicKeyToken=""31bf3856ad364e35"" language=""neutral"" versionScope=""nonSxS"" xmlns:wcm=""http://schemas.microsoft.com/WMIConfig/2002/State"">");
            sb.AppendLine(@"      <FirstLogonCommands>");
            sb.AppendLine(@"        <SynchronousCommand wcm:action=""add"">");
            sb.AppendLine(@"          <Order>1</Order>");
            sb.AppendLine(@"          <Description>Launch OS USB Toolkit Post-Install Assistant</Description>");
            sb.AppendLine(@"          <CommandLine>cmd.exe /c for %i in (C D E F G H I J K L M N O P Q R S T U V W X Y Z) do if exist %i:\OSUSB_Tools\OSUSB_MARKER.json start &quot;&quot; &quot;%i:\OSUSB_Tools\OsUsbToolkit.exe&quot; --mode=postinstall</CommandLine>");
            sb.AppendLine(@"          <RequiresUserInput>false</RequiresUserInput>");
            sb.AppendLine(@"        </SynchronousCommand>");
            sb.AppendLine(@"      </FirstLogonCommands>");
            sb.AppendLine(@"    </component>");
            sb.AppendLine(@"  </settings>");
        }

        sb.AppendLine(@"</unattend>");
        return sb.ToString();
    }

    public string GenerateSetupCompleteCmd()
    {
        return """
@echo off
REM =====================================================================
REM OS USB Toolkit - Post-Install Hook (SetupComplete.cmd)
REM Registers RunOnce so the Post-Install Assistant opens on First Logon
REM =====================================================================
setlocal EnableDelayedExpansion

for %%d in (C D E F G H I J K L M N O P Q R S T U V W X Y Z) do (
    if exist "%%d:\OSUSB_Tools\OSUSB_MARKER.json" (
        set "USB_ROOT=%%d:"
        goto :FOUND
    )
)
goto :EOF

:FOUND
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce" /v "OsUsbToolkitPostInstall" /t REG_SZ /d "\"%USB_ROOT%\OSUSB_Tools\OsUsbToolkit.exe\" --mode=postinstall" /f

REM Install offline network drivers immediately during SetupComplete if present
if exist "%USB_ROOT%\OSUSB_Tools\drivers_offline\network" (
    pnputil /add-driver "%USB_ROOT%\OSUSB_Tools\drivers_offline\network\*.inf" /subdirs /install > "%SystemRoot%\Temp\osusb_netdriver.log" 2>&1
)

endlocal
""";
    }

    public string GenerateVentoyAutoRunBat()
    {
        return """
@echo off
REM =====================================================================
REM OS USB Toolkit - WinPE VentoyAutoRun Hook
REM Ensures SetupComplete.cmd is staged and makes OsUsbWinPE accessible
REM =====================================================================
for %%d in (C D E F G H I J K L M N O P Q R S T U V W X Y Z) do (
    if exist "%%d:\OSUSB_Tools\OSUSB_MARKER.json" (
        set "OSUSB_DRIVE=%%d:"
        echo [OS USB Toolkit] Detected toolkit USB at %%d:\
        echo [OS USB Toolkit] Press Shift+F10 and run "%%d:\OSUSB_Tools\OsUsbWinPE.exe" for Pre-OS Hardware Check and Backup.
        goto :DONE
    )
)
:DONE
""";
    }

    public void CreateWindowsInjectionArchive(string outputZipPath)
    {
        var dir = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (File.Exists(outputZipPath))
        {
            File.Delete(outputZipPath);
        }

        using var archive = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);

        WriteTextEntry(archive, "VentoyAutoRun.bat", GenerateVentoyAutoRunBat());
        WriteTextEntry(archive, @"$OEM$\$$\Setup\Scripts\SetupComplete.cmd", GenerateSetupCompleteCmd());
    }

    public void WriteAllVentoyScripts(string usbRoot)
    {
        var scriptDir = Path.Combine(usbRoot, "ventoy", "script");
        var injectDir = Path.Combine(usbRoot, "ventoy", "inject");
        Directory.CreateDirectory(scriptDir);
        Directory.CreateDirectory(injectDir);

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(
            Path.Combine(scriptDir, "autounattend_win11.xml"),
            GenerateWindowsUnattendXml(bypassWin11Requirements: false, enablePostInstallHook: true),
            utf8NoBom);

        File.WriteAllText(
            Path.Combine(scriptDir, "autounattend_win11_bypass.xml"),
            GenerateWindowsUnattendXml(bypassWin11Requirements: true, enablePostInstallHook: true),
            utf8NoBom);

        File.WriteAllText(
            Path.Combine(scriptDir, "autounattend_win10.xml"),
            GenerateWindowsUnattendXml(bypassWin11Requirements: false, enablePostInstallHook: true),
            utf8NoBom);

        CreateWindowsInjectionArchive(Path.Combine(injectDir, "win_postinstall_hook.zip"));
    }

    private static void WriteTextEntry(ZipArchive archive, string entryPath, string content)
    {
        var entry = archive.CreateEntry(entryPath.Replace('\\', '/'), CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
