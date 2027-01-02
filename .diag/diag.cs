#:property AllowUnsafeBlocks=true
using System.Runtime.InteropServices;

Console.WriteLine();
Console.WriteLine($"{Environment.OSVersion} mode={Native.RtlQueryProcessPlaceholderCompatibilityMode()} process={Environment.ProcessPath}");
foreach (var (hydration, population, flags) in new (ushort, ushort, int)[] { (3, 3, 1) })
{
    var root = Directory.CreateTempSubdirectory("diag-").FullName;
    Directory.CreateDirectory(Path.Combine(root, "empty"));
    Directory.CreateDirectory(Path.Combine(root, "dir", "nested"));
    File.WriteAllText(Path.Combine(root, "dir", "nested", "file.txt"), "text");
    File.WriteAllText(Path.Combine(root, "file.txt"), "text");
    var registration = new Registration { StructSize = Marshal.SizeOf<Registration>(), ProviderName = "Diag", ProviderVersion = "1", ProviderId = Guid.NewGuid() };
    var policies = new Policies { StructSize = Marshal.SizeOf<Policies>(), Hydration = hydration, Population = population };
    Console.WriteLine($"== hydration={hydration} population={population} flags={flags} register={Native.CfRegisterSyncRoot(root, in registration, in policies, 0):x}");
    foreach (var entry in Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories))
    {
        if (File.Exists(entry))
        {
            using var file = File.OpenHandle(entry, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Console.WriteLine($"  {Path.GetRelativePath(root, entry)} convert={Native.CfConvertToPlaceholder(file.DangerousGetHandle(), 0, 0, 1, 0, 0):x}");
            continue;
        }
        var open = Native.CfOpenFileWithOplock(entry, 2, out var handle);
        var convert = Native.CfConvertToPlaceholder(handle, 0, 0, Directory.Exists(entry) ? flags : flags & 1, 0, 0);
        Native.CfCloseHandle(handle);
        Console.WriteLine($"  {Path.GetRelativePath(root, entry)} open={open:x} convert={convert:x}");
    }
    foreach (var mode in args.Length > 0 ? new sbyte[] { 0, 2 } : [0])
    {
        var previous = Native.RtlSetProcessPlaceholderCompatibilityMode(mode);
        Console.WriteLine($" mode {mode} (was {previous})");
        try
        {
            foreach (var info in new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            {
                Console.WriteLine($"  {Path.GetRelativePath(root, info.FullName)} listed=[{info.Attributes}] get=[{File.GetAttributes(info.FullName)}] target={info.LinkTarget ?? "null"}");
            }
        }
        catch (Exception e) { Console.WriteLine($"  {e.GetType().Name} {e.Message}"); }
    }
    Native.RtlSetProcessPlaceholderCompatibilityMode(2);
    File.WriteAllText(Path.Combine(root, "file.txt"), "changed");
    File.WriteAllText(Path.Combine(root, "dir", "new.txt"), "new");
    File.Move(Path.Combine(root, "dir", "new.txt"), Path.Combine(root, "dir", "nested", "file.txt"), overwrite: true);
    Console.WriteLine($" after writes: {File.ReadAllText(Path.Combine(root, "file.txt"))} {File.GetAttributes(Path.Combine(root, "file.txt"))} {File.ReadAllText(Path.Combine(root, "dir", "nested", "file.txt"))}");
    Console.WriteLine($" unregister={Native.CfUnregisterSyncRoot(root):x}");
}

static class Native
{
    [DllImport("ntdll.dll")] internal static extern sbyte RtlQueryProcessPlaceholderCompatibilityMode();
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
