using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Kiji.Incremental;

[SupportedOSPlatform("windows")]
internal static class WindowsFile
{
    private const uint Delete = 0x00010000;
    private const uint OpenExisting = 3;
    private const int FileRenameInfoEx = 22;
    private const int ReplaceIfExists = 0x1;
    private const int PosixSemantics = 0x2;
    private const int IgnoreReadOnlyAttribute = 0x40;

    internal static void Replace(string source, string destination)
    {
        using var handle = CreateFileW(Extended(source), Delete, FileShare.ReadWrite | FileShare.Delete, 0, OpenExisting, 0, 0);
        if (handle.IsInvalid || !Rename(handle, Extended(destination)))
        {
            throw new IOException($"Cannot replace '{destination}'. {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
        }
    }

    private static bool Rename(SafeFileHandle handle, string destination)
    {
        var name = Encoding.Unicode.GetBytes(destination);
        var lengthOffset = 2 * IntPtr.Size;
        var nameOffset = lengthOffset + sizeof(int);
        var information = new byte[nameOffset + name.Length + sizeof(char)];
        BitConverter.TryWriteBytes(information, ReplaceIfExists | PosixSemantics | IgnoreReadOnlyAttribute);
        BitConverter.TryWriteBytes(information.AsSpan(lengthOffset), name.Length);
        name.CopyTo(information, nameOffset);
        return SetFileInformationByHandle(handle, FileRenameInfoEx, information, information.Length);
    }

    private static string Extended(string path)
    {
        var full = Path.GetFullPath(path);
        return full.StartsWith(@"\\", StringComparison.Ordinal) ? full : @"\\?\" + full;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, byte[] information, int size);
}
