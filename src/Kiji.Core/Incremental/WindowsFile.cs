using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Kiji.Incremental;

[SupportedOSPlatform("windows")]
internal static class WindowsFile
{
    private const uint DeleteAccess = 0x00010000;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePoint = 0x00200000;
    private const int FileDispositionInfoEx = 21;
    private const int DispositionDelete = 0x1;
    private const int DispositionPosixSemantics = 0x2;
    private const int DispositionIgnoreReadOnlyAttribute = 0x10;
    private const int FileRenameInfoEx = 22;
    private const int RenameReplaceIfExists = 0x1;
    private const int RenamePosixSemantics = 0x2;
    private const int RenameIgnoreReadOnlyAttribute = 0x40;

    internal static void Replace(string source, string destination)
    {
        using var handle = OpenForDeletion(source);
        if (handle.IsInvalid || !Rename(handle, Extended(destination)))
        {
            throw Failure("replace", destination);
        }
    }

    internal static void Delete(string path)
    {
        using var handle = OpenForDeletion(path);
        var information = BitConverter.GetBytes(DispositionDelete | DispositionPosixSemantics | DispositionIgnoreReadOnlyAttribute);
        if (handle.IsInvalid || !SetFileInformationByHandle(handle, FileDispositionInfoEx, information, information.Length))
        {
            throw Failure("delete", path);
        }
    }

    private static SafeFileHandle OpenForDeletion(string path) =>
        CreateFileW(Extended(path), DeleteAccess, FileShare.ReadWrite | FileShare.Delete, 0, OpenExisting, OpenReparsePoint, 0);

    private static IOException Failure(string action, string path) =>
        new($"Cannot {action} '{path}'. {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");

    private static bool Rename(SafeFileHandle handle, string destination)
    {
        var name = Encoding.Unicode.GetBytes(destination);
        var lengthOffset = 2 * IntPtr.Size;
        var nameOffset = lengthOffset + sizeof(int);
        var information = new byte[nameOffset + name.Length + sizeof(char)];
        BitConverter.TryWriteBytes(information, RenameReplaceIfExists | RenamePosixSemantics | RenameIgnoreReadOnlyAttribute);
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
