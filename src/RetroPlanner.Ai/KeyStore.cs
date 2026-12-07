using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace RetroPlanner.Ai;

/// <summary>Where AI keys are kept. Keys are never written to the database or any file of the app.</summary>
public interface IKeyStore
{
    string? Get(long connectionId);

    void Set(long connectionId, string key);

    void Delete(long connectionId);
}

/// <summary>
/// Keys in Windows Credential Manager (Control Panel > Credential Manager > Windows
/// Credentials), one generic credential per connection, readable only by this Windows user.
/// </summary>
public sealed class WindowsCredentialStore : IKeyStore
{
    private const int CredTypeGeneric = 1;
    private const int CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public static string Target(long connectionId) => $"RetroPlanner AI connection {connectionId}";

    public string? Get(long connectionId)
    {
        if (!CredRead(Target(connectionId), CredTypeGeneric, 0, out IntPtr ptr))
        {
            int error = Marshal.GetLastWin32Error();
            return error == ErrorNotFound ? null : throw Failure("read", error);
        }

        try
        {
            var cred = Marshal.PtrToStructure<Credential>(ptr);
            if (cred.CredentialBlobSize == 0 || cred.CredentialBlob == IntPtr.Zero)
            {
                return null;
            }

            return Marshal.PtrToStringUni(cred.CredentialBlob, cred.CredentialBlobSize / 2);
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public void Set(long connectionId, string key)
    {
        byte[] blob = Encoding.Unicode.GetBytes(key);
        IntPtr blobPtr = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var cred = new Credential
            {
                Type = CredTypeGeneric,
                TargetName = Target(connectionId),
                Comment = "API key for an AI service used by SimpleCast RetroPlanner",
                CredentialBlobSize = blob.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                UserName = "RetroPlanner",
            };
            if (!CredWrite(ref cred, 0))
            {
                throw Failure("save", Marshal.GetLastWin32Error());
            }
        }
        finally
        {
            Array.Clear(blob);
            Marshal.FreeHGlobal(blobPtr);
        }
    }

    public void Delete(long connectionId)
    {
        if (!CredDelete(Target(connectionId), CredTypeGeneric, 0))
        {
            int error = Marshal.GetLastWin32Error();
            if (error != ErrorNotFound)
            {
                throw Failure("delete", error);
            }
        }
    }

    private static Data.RetroPlannerException Failure(string action, int error) =>
        new($"Windows Credential Manager could not {action} the key: {new Win32Exception(error).Message}");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

#pragma warning disable SYSLIB1054 // DllImport keeps the struct marshalling simple; nothing here is hot.
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll", SetLastError = false)]
    private static extern void CredFree(IntPtr buffer);
#pragma warning restore SYSLIB1054
}

/// <summary>Keys held in memory only, for tests.</summary>
public sealed class MemoryKeyStore : IKeyStore
{
    private readonly Dictionary<long, string> _keys = [];

    public string? Get(long connectionId) => _keys.GetValueOrDefault(connectionId);

    public void Set(long connectionId, string key) => _keys[connectionId] = key;

    public void Delete(long connectionId) => _keys.Remove(connectionId);
}
