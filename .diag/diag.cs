#:property AllowUnsafeBlocks=true
using System.Runtime.InteropServices;

var root = args[1];
if (args[0] == "unregister") { Console.WriteLine($"unregister={Native.CfUnregisterSyncRoot(root):x}"); return 0; }
if (args[0] == "register")
{
    var registration = new Registration { StructSize = Marshal.SizeOf<Registration>(), ProviderName = "Diag", ProviderVersion = "1", ProviderId = Guid.NewGuid() };
    var policies = new Policies { StructSize = Marshal.SizeOf<Policies>(), Hydration = 3, Population = 3 };
    Marshal.ThrowExceptionForHR(Native.CfRegisterSyncRoot(root, in registration, in policies, 0));
    foreach (var entry in Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories))
    {
        if (File.Exists(entry))
        {
            using var file = File.OpenHandle(entry, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Marshal.ThrowExceptionForHR(Native.CfConvertToPlaceholder(file.DangerousGetHandle(), 0, 0, 1, 0, 0));
            continue;
        }
        Marshal.ThrowExceptionForHR(Native.CfOpenFileWithOplock(entry, 2, out var handle));
        Marshal.ThrowExceptionForHR(Native.CfConvertToPlaceholder(handle, 0, 0, 1, 0, 0));
        Native.CfCloseHandle(handle);
    }
}
Native.RtlSetProcessPlaceholderCompatibilityMode(2);
var entries = new DirectoryInfo(root).GetFileSystemInfos("*", SearchOption.AllDirectories);
Console.WriteLine($"{args[0]}: {entries.Count(e => e.Attributes.HasFlag(FileAttributes.ReparsePoint))} placeholders of {entries.Length} entries, {entries.Count(e => e.LinkTarget is not null)} links");
return 0;

static class Native
{
    [DllImport("ntdll.dll")] internal static extern sbyte RtlSetProcessPlaceholderCompatibilityMode(sbyte mode);
    [DllImport("CldApi.dll", CharSet = CharSet.Unicode)] internal static extern int CfRegisterSyncRoot(string path, in Registration registration, in Policies policies, int flags);
    [DllImport("CldApi.dll", CharSet = CharSet.Unicode)] internal static extern int CfUnregisterSyncRoot(string path);
    [DllImport("CldApi.dll", CharSet = CharSet.Unicode)] internal static extern int CfOpenFileWithOplock(string path, int flags, out nint handle);
    [DllImport("CldApi.dll")] internal static extern int CfConvertToPlaceholder(nint handle, nint identity, int identityLength, int flags, nint usn, nint overlapped);
    [DllImport("CldApi.dll")] internal static extern void CfCloseHandle(nint handle);
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct Registration { internal int StructSize; internal string ProviderName; internal string ProviderVersion; internal nint A; internal int B; internal nint C; internal int D; internal Guid ProviderId; }
[StructLayout(LayoutKind.Sequential)]
struct Policies { internal int StructSize; internal ushort Hydration; internal ushort H2; internal ushort Population; internal ushort P2; internal int InSync; internal int HardLink; internal int Management; }
