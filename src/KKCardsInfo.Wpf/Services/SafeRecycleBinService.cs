using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using KKCardsInfo.Core.Mods;
using Microsoft.Win32;

namespace KKCardsInfo.Wpf.Services;

/// <summary>
/// Recycle-bin operation that never falls back to permanent deletion.
/// Files that Windows cannot recycle are returned as CannotRecycle so the caller can ask the user.
/// </summary>
public sealed class SafeRecycleBinService : IRecycleBinService
{
    private const uint FOF_SILENT = 0x0004;
    private const uint FOF_NOCONFIRMATION = 0x0010;
    private const uint FOF_ALLOWUNDO = 0x0040;
    private const uint FOF_NOERRORUI = 0x0400;
    private const uint FOFX_RECYCLEONDELETE = 0x00080000;
    private const uint FOFX_EARLYFAILURE = 0x00100000;

    private static readonly Guid FileOperationClsid = new("3ad05575-8857-4850-9277-11b85bdb8e09");
    private static readonly Guid ShellItemIid = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    [ComImport]
    [Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        [PreserveSig] int Advise(IntPtr pfops, out uint pdwCookie);
        [PreserveSig] int Unadvise(uint dwCookie);
        [PreserveSig] int SetOperationFlags(uint dwOperationFlags);
        [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
        [PreserveSig] int SetProgressDialog(IntPtr popd);
        [PreserveSig] int SetProperties(IntPtr pproparray);
        [PreserveSig] int SetOwnerWindow(IntPtr hwndOwner);
        [PreserveSig] int ApplyPropertiesToItem(IShellItem psiItem);
        [PreserveSig] int ApplyPropertiesToItems(IntPtr punkItems);
        [PreserveSig] int RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
        [PreserveSig] int RenameItems(IntPtr pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
        [PreserveSig] int MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, IntPtr pszNewName, IntPtr pfopsItem);
        [PreserveSig] int MoveItems(IntPtr punkItems, IShellItem psiDestinationFolder);
        [PreserveSig] int CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, IntPtr pszNewName, IntPtr pfopsItem);
        [PreserveSig] int CopyItems(IntPtr punkItems, IShellItem psiDestinationFolder);
        [PreserveSig] int DeleteItem(IShellItem psiItem, IntPtr pfopsItem);
        [PreserveSig] int DeleteItems(IntPtr punkItems);
        [PreserveSig] int NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, IntPtr pszTemplateName, IntPtr pfopsItem);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool pfAnyOperationsAborted);
    }

    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem? ppv);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(
        string lpszVolumeMountPoint,
        StringBuilder lpszVolumeName,
        int cchBufferLength);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    public RecycleFileResult Recycle(string filePath)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new RecycleFileResult(RecycleFileOutcome.Failed, ex.Message);
        }

        if (!File.Exists(fullPath))
            return new RecycleFileResult(RecycleFileOutcome.Failed, "The mod file no longer exists.");

        var preflight = Preflight(fullPath);
        if (preflight != null)
            return preflight.Value;

        IShellItem? shellItem = null;
        IFileOperation? operation = null;
        try
        {
            var shellItemIid = ShellItemIid;
            var hr = SHCreateItemFromParsingName(fullPath, IntPtr.Zero, ref shellItemIid, out shellItem);
            if (hr < 0 || shellItem == null)
                return new RecycleFileResult(
                    RecycleFileOutcome.CannotRecycle,
                    $"Windows could not open the file for recycling: {HResultMessage(hr)}");

            var operationType = Type.GetTypeFromCLSID(FileOperationClsid);
            if (operationType == null)
                return new RecycleFileResult(RecycleFileOutcome.CannotRecycle, "Windows file operation is unavailable.");
            operation = (IFileOperation?)Activator.CreateInstance(operationType);
            if (operation == null)
                return new RecycleFileResult(RecycleFileOutcome.CannotRecycle, "Windows file operation could not be created.");

            const uint flags = FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI |
                               FOFX_RECYCLEONDELETE | FOFX_EARLYFAILURE;
            ThrowIfFailed(operation.SetOperationFlags(flags));
            ThrowIfFailed(operation.SetOwnerWindow(IntPtr.Zero));
            ThrowIfFailed(operation.DeleteItem(shellItem, IntPtr.Zero));
            ThrowIfFailed(operation.PerformOperations());
            ThrowIfFailed(operation.GetAnyOperationsAborted(out var aborted));
            if (aborted)
            {
                return File.Exists(fullPath)
                    ? new RecycleFileResult(RecycleFileOutcome.CannotRecycle, "Windows aborted the recycle operation.")
                    : new RecycleFileResult(RecycleFileOutcome.Recycled);
            }

            return File.Exists(fullPath)
                ? new RecycleFileResult(RecycleFileOutcome.CannotRecycle, "Windows did not move the file to the Recycle Bin.")
                : new RecycleFileResult(RecycleFileOutcome.Recycled);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            if (!File.Exists(fullPath))
                return new RecycleFileResult(RecycleFileOutcome.Recycled);
            return new RecycleFileResult(RecycleFileOutcome.CannotRecycle, $"Windows could not recycle the file: {ex.Message}");
        }
        finally
        {
            if (operation != null)
                Marshal.FinalReleaseComObject(operation);
            if (shellItem != null)
                Marshal.FinalReleaseComObject(shellItem);
        }
    }

    private static RecycleFileResult? Preflight(string fullPath)
    {
        try
        {
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(root))
                return new RecycleFileResult(RecycleFileOutcome.CannotRecycle, "The file has no drive root.");

            DriveInfo drive;
            try
            {
                drive = new DriveInfo(root);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                return new RecycleFileResult(RecycleFileOutcome.CannotRecycle, $"Could not inspect the drive: {ex.Message}");
            }

            if (!drive.IsReady)
                return new RecycleFileResult(RecycleFileOutcome.CannotRecycle, "The drive is not ready.");
            if (drive.DriveType != DriveType.Fixed)
            {
                return new RecycleFileResult(
                    RecycleFileOutcome.CannotRecycle,
                    $"Drive type '{drive.DriveType}' does not provide a Windows Recycle Bin.");
            }

            if (IsNoRecyclePolicyEnabled())
                return new RecycleFileResult(RecycleFileOutcome.CannotRecycle, "The Recycle Bin is disabled by policy.");

            var volumeKey = GetRecycleBinVolumeRegistryKey(root);
            int? maxCapacityMb = null;
            if (volumeKey != null)
            {
                using var key = Registry.CurrentUser.OpenSubKey(volumeKey);
                if (key != null)
                {
                    if (ReadDword(key, "NukeOnDelete") is > 0)
                    {
                        return new RecycleFileResult(
                            RecycleFileOutcome.CannotRecycle,
                            "The Recycle Bin is disabled for this drive (NukeOnDelete).");
                    }
                    maxCapacityMb = ReadDword(key, "MaxCapacity");
                }
            }

            var fileLength = new FileInfo(fullPath).Length;
            var maxCapacityBytes = maxCapacityMb is > 0
                ? maxCapacityMb.Value * 1024L * 1024L
                : (long?)(drive.TotalSize * 0.05);
            if (maxCapacityBytes is > 0 && fileLength > maxCapacityBytes.Value)
            {
                return new RecycleFileResult(
                    RecycleFileOutcome.CannotRecycle,
                    $"File size exceeds the Recycle Bin capacity for {drive.Name}.");
            }

            if (TryGetRecycleBinInfo(root, out var currentSize) &&
                maxCapacityBytes is > 0 &&
                currentSize + fileLength > maxCapacityBytes.Value)
            {
                return new RecycleFileResult(
                    RecycleFileOutcome.CannotRecycle,
                    $"The Recycle Bin on {drive.Name} does not have enough remaining capacity for this file.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new RecycleFileResult(RecycleFileOutcome.CannotRecycle, $"Could not check Recycle Bin support: {ex.Message}");
        }

        return null;
    }

    private static bool IsNoRecyclePolicyEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer");
            return ReadDword(key, "NoRecycleFiles") is > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static string? GetRecycleBinVolumeRegistryKey(string root)
    {
        try
        {
            var buffer = new StringBuilder(1024);
            if (!GetVolumeNameForVolumeMountPoint(root, buffer, buffer.Capacity))
                return null;
            var volumeName = buffer.ToString().TrimEnd('\\');
            var start = volumeName.IndexOf('{');
            var end = volumeName.LastIndexOf('}');
            if (start < 0 || end <= start)
                return null;
            var guid = volumeName.Substring(start, end - start + 1);
            return @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + guid;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static int? ReadDword(RegistryKey? key, string name)
    {
        if (key == null)
            return null;
        if (key.GetValue(name) is int value)
            return value;
        if (key.GetValue(name) is long longValue && longValue is >= int.MinValue and <= int.MaxValue)
            return (int)longValue;
        return null;
    }

    private static bool TryGetRecycleBinInfo(string root, out long currentSize)
    {
        currentSize = 0;
        try
        {
            var info = new ShQueryRbInfo { cbSize = (uint)Marshal.SizeOf<ShQueryRbInfo>() };
            var hr = SHQueryRecycleBin(root, ref info);
            if (hr < 0)
                return false;
            currentSize = info.i64Size;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ThrowIfFailed(int hr)
    {
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr);
    }

    private static string HResultMessage(int hr)
    {
        try
        {
            var message = Marshal.GetExceptionForHR(hr)?.Message;
            return string.IsNullOrWhiteSpace(message) ? $"HRESULT 0x{hr:X8}" : message;
        }
        catch
        {
            return $"HRESULT 0x{hr:X8}";
        }
    }
}
