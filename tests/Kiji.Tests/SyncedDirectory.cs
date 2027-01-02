using System.Runtime.InteropServices;
using Xunit;

namespace Kiji.Tests;

internal sealed class SyncedDirectory : IDisposable
{
    private const ushort AlwaysFull = 3;
    private const int WriteAccess = 2;
    private const int MarkInSync = 1;
    private readonly string _path;

    private SyncedDirectory(string path)
    {
        _path = path;
    }

    public void Dispose()
    {
        foreach (var directory in Directory.GetDirectories(_path)) { Directory.Delete(directory, recursive: true); }
        foreach (var file in Directory.GetFiles(_path)) { File.Delete(file); }
        CfUnregisterSyncRoot(_path);
    }

    internal static SyncedDirectory Create(string path)
    {
        var registration = new SyncRegistration
        {
            StructSize = Marshal.SizeOf<SyncRegistration>(),
            ProviderName = "Kiji tests",
            ProviderVersion = "1.0",
            ProviderId = new Guid("6d1b5a0e-53c8-4c0e-9d0a-0a8f5a3f7c11"),
        };
        var policies = new SyncPolicies
        {
            StructSize = Marshal.SizeOf<SyncPolicies>(),
            Hydration = AlwaysFull,
            Population = AlwaysFull,
        };
        CfRegisterSyncRoot(path, in registration, in policies, 0);
        var synced = new SyncedDirectory(path);
        try
        {
            foreach (var entry in Directory.GetFileSystemEntries(path, "*", SearchOption.AllDirectories)) { ConvertToPlaceholder(entry); }
            return synced;
        }
        catch
        {
            synced.Dispose();
            throw;
        }
    }

    private static void ConvertToPlaceholder(string path)
    {
        CfOpenFileWithOplock(path, WriteAccess, out var handle);
        try { CfConvertToPlaceholder(handle, 0, 0, MarkInSync, 0, 0); }
        finally { CfCloseHandle(handle); }
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint), $"'{path}' is not a placeholder.");
    }

    [DllImport("CldApi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CfRegisterSyncRoot(string path, in SyncRegistration registration, in SyncPolicies policies, int flags);

    [DllImport("CldApi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CfUnregisterSyncRoot(string path);

    [DllImport("CldApi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CfOpenFileWithOplock(string path, int flags, out nint handle);

    [DllImport("CldApi.dll", ExactSpelling = true, PreserveSig = false)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CfConvertToPlaceholder(nint handle, nint identity, int identityLength, int flags, nint usn, nint overlapped);

    [DllImport("CldApi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CfCloseHandle(nint handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SyncRegistration
    {
        internal int StructSize;
        internal string ProviderName;
        internal string ProviderVersion;
        internal nint SyncRootIdentity;
        internal int SyncRootIdentityLength;
        internal nint FileIdentity;
        internal int FileIdentityLength;
        internal Guid ProviderId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SyncPolicies
    {
        internal int StructSize;
        internal ushort Hydration;
        internal ushort HydrationModifier;
        internal ushort Population;
        internal ushort PopulationModifier;
        internal int InSync;
        internal int HardLink;
        internal int PlaceholderManagement;
    }
}
