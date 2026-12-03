namespace OsUsbToolkit.Core.Services;

public static class ToolkitPathResolver
{
    public const string MarkerRelativePath = @"OSUSB_Tools\OSUSB_MARKER.json";

    public static string? FindToolkitUsbRoot()
    {
        // 1. Check current application directory ancestry first
        var baseDir = AppContext.BaseDirectory;
        var dir = new DirectoryInfo(baseDir);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, MarkerRelativePath)))
            {
                return dir.FullName;
            }
            if (File.Exists(Path.Combine(dir.FullName, "OSUSB_MARKER.json")) && dir.Parent != null)
            {
                return dir.Parent.FullName;
            }
            dir = dir.Parent;
        }

        // 2. Scan all ready logical drives for the marker file
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                var marker = Path.Combine(drive.RootDirectory.FullName, MarkerRelativePath);
                if (File.Exists(marker))
                {
                    return drive.RootDirectory.FullName;
                }
            }
            catch
            {
                // Ignore inaccessible drives
            }
        }

        return null;
    }

    public static string ResolveAssetPath(string fileName)
    {
        var usbRoot = FindToolkitUsbRoot();
        if (usbRoot != null)
        {
            var usbCatalog = Path.Combine(usbRoot, "OSUSB_Tools", "catalogs", fileName);
            if (File.Exists(usbCatalog)) return usbCatalog;

            var usbLinux = Path.Combine(usbRoot, "OSUSB_Tools", "linux", fileName);
            if (File.Exists(usbLinux)) return usbLinux;
        }

        var localCatalog = Path.Combine(AppContext.BaseDirectory, "catalogs", fileName);
        if (File.Exists(localCatalog)) return localCatalog;

        var localAsset = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
        if (File.Exists(localAsset)) return localAsset;

        return Path.Combine(AppContext.BaseDirectory, fileName);
    }

    public static string GetOfflineDriversDir(string? usbRoot = null)
    {
        usbRoot ??= FindToolkitUsbRoot();
        if (usbRoot != null)
        {
            return Path.Combine(usbRoot, "OSUSB_Tools", "drivers_offline");
        }
        return Path.Combine(AppContext.BaseDirectory, "drivers_offline");
    }

    public static string GetOfflineAppsDir(string? usbRoot = null)
    {
        usbRoot ??= FindToolkitUsbRoot();
        if (usbRoot != null)
        {
            return Path.Combine(usbRoot, "OSUSB_Tools", "apps_offline");
        }
        return Path.Combine(AppContext.BaseDirectory, "apps_offline");
    }
}
