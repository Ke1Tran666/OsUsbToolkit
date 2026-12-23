namespace OsUsbToolkit.Core.Models;

public enum OsResetMode
{
    /// <summary>
    /// Removes all personal files, apps, and settings (MDM_RemoteWipe: doWipeMethod).
    /// </summary>
    RemoveEverything = 0,

    /// <summary>
    /// Removes everything and securely cleans the drive (MDM_RemoteWipe: doWipeProtectedMethod).
    /// </summary>
    RemoveEverythingCleanDrive = 1,

    /// <summary>
    /// Reinstalls Windows and removes apps/settings while keeping personal files (MDM_RemoteWipe: doWipePersistUserDataMethod).
    /// </summary>
    KeepMyFiles = 2
}

public class OsResetOptions
{
    public OsResetMode Mode { get; set; } = OsResetMode.RemoveEverything;
    public bool AutomateOobe { get; set; } = true;
    public string LocalAccountName { get; set; } = "Admin";
    public string LocalAccountPassword { get; set; } = string.Empty;
    public string ComputerName { get; set; } = string.Empty;
    public string TimeZone { get; set; } = "SE Asia Standard Time";
    public string UiLocale { get; set; } = "en-US";
    public bool BypassMicrosoftAccount { get; set; } = true;
    public bool AutoLaunchPostInstallToolkit { get; set; } = true;
    public bool CleanUpOemFilesAfterSetup { get; set; } = true;
}

public class OsResetPreflightReport
{
    public bool IsAdministrator { get; set; }
    public bool IsSupportedWindows { get; set; }
    public string WindowsVersionText { get; set; } = "Không xác định";
    public bool IsWinReEnabled { get; set; }
    public string WinReLocation { get; set; } = string.Empty;
    public string WinReStatusText { get; set; } = "Chưa kiểm tra";
    public bool IsMdmWipeSupported { get; set; }
    public string MdmWipeStatusText { get; set; } = "Chưa kiểm tra";
    public bool IsOnAcPower { get; set; } = true;
    public string PowerStatusText { get; set; } = "Nguồn điện AC";
    public double SystemDriveFreeGb { get; set; }
    public bool HasEnoughFreeSpace { get; set; }
    public bool HasStagedOemAutomation { get; set; }
    public List<string> Warnings { get; set; } = new();
    public List<string> Blockers { get; set; } = new();

    public bool CanRunAutomatedReset =>
        IsAdministrator &&
        IsSupportedWindows &&
        IsWinReEnabled &&
        IsMdmWipeSupported &&
        HasEnoughFreeSpace &&
        Blockers.Count == 0;
}

public class OsResetStagingResult
{
    public string OemDirectory { get; set; } = string.Empty;
    public string ResetConfigPath { get; set; } = string.Empty;
    public string ApplyScriptPath { get; set; } = string.Empty;
    public string UnattendPath { get; set; } = string.Empty;
    public string SetupCompletePath { get; set; } = string.Empty;
    public bool BackedUpExistingResetConfig { get; set; }
}
