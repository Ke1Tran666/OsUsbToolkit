using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace OsUsbToolkit.Core.Services;

/// <summary>
/// Lightweight memory & hardware-tier helper for keeping RAM footprint minimal
/// on low-memory PCs, WinPE environments, and older Windows versions.
/// </summary>
public static class SystemMemoryOptimizer
{
    private static readonly object TrimLock = new();
    private static long _lastTrimTickMs;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(
        IntPtr hProcess,
        IntPtr dwMinimumWorkingSetSize,
        IntPtr dwMaximumWorkingSetSize,
        uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr hProcess,
        IntPtr dwMinimumWorkingSetSize,
        IntPtr dwMaximumWorkingSetSize);

    /// <summary>
    /// Returns total available system memory in megabytes (safe across all Windows versions & WinPE).
    /// </summary>
    public static long GetSystemTotalRamMb()
    {
        try
        {
            var totalBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (totalBytes > 0)
            {
                return totalBytes / (1024L * 1024L);
            }
        }
        catch
        {
            // Ignore
        }
        return 8192;
    }

    /// <summary>
    /// True on low-RAM machines (<= 4 GB RAM, e.g. WinPE, old laptops, minimal VMs).
    /// </summary>
    public static bool IsLowMemoryMachine => GetSystemTotalRamMb() <= 4608;

    /// <summary>
    /// Gently compacts managed heap and trims unused OS working set pages.
    /// Debounced so repeated tab switches never cause GC thrashing.
    /// </summary>
    public static void TrimMemory(bool compactLoh = false, int minIntervalMs = 3000)
    {
        long now = Environment.TickCount64;
        lock (TrimLock)
        {
            if (now - _lastTrimTickMs < minIntervalMs)
            {
                return;
            }
            _lastTrimTickMs = now;
        }

        try
        {
            if (compactLoh)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: false, compacting: true);
            }
            else
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
            }

            TrimWorkingSetNative();
        }
        catch
        {
            // Never crash on restricted environments
        }
    }

    /// <summary>
    /// Requests the Windows memory manager to release unused working set pages back to the OS.
    /// Safe on Windows 7/8/10/11 and WinPE.
    /// </summary>
    public static void TrimWorkingSetNative()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            using var proc = Process.GetCurrentProcess();
            var handle = proc.Handle;
            if (!SetProcessWorkingSetSizeEx(handle, (IntPtr)(-1), (IntPtr)(-1), 0))
            {
                _ = SetProcessWorkingSetSize(handle, (IntPtr)(-1), (IntPtr)(-1));
            }
        }
        catch
        {
            // Ignore on restricted permissions / older OS
        }
    }
}
