using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Saraj.Platform.Security;

/// <summary>Which secret.</summary>
public enum SecretKind
{
    GeminiApiKey,
    AnthropicApiKey,
}

/// <summary>
/// API keys in Windows Credential Manager (generic credentials, this user, this PC only). Keys never go into
/// settings files, logs or URLs. You can see or delete them in Control Panel → Credential Manager →
/// Windows Credentials, under "Saraj:".
/// </summary>
public static partial class CredentialStore
{
    private const int CRED_TYPE_GENERIC = 1;
    private const int CRED_PERSIST_LOCAL_MACHINE = 2;
    private const int ERROR_NOT_FOUND = 1168;
    private const int MaxBlobBytes = 2560;

    public static string TargetName(SecretKind kind) => kind switch
    {
        SecretKind.GeminiApiKey => "Saraj:gemini-api-key",
        SecretKind.AnthropicApiKey => "Saraj:anthropic-api-key",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static void Save(SecretKind kind, string secret) => Save(TargetName(kind), secret);

    public static string? Read(SecretKind kind) => Read(TargetName(kind));

    /// <summary>Removes the key. Returns false if there wasn't one.</summary>
    public static bool Delete(SecretKind kind) => Delete(TargetName(kind));

    public static bool Exists(SecretKind kind) => Read(kind) is not null;

    internal static unsafe void Save(string target, string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        var blob = Encoding.UTF8.GetBytes(secret.Trim());
        if (blob.Length > MaxBlobBytes)
        {
            throw new ArgumentException("That key is too long to be an API key.", nameof(secret));
        }

        try
        {
            fixed (byte* data = blob)
            fixed (char* targetName = target)
            fixed (char* userName = "Saraj")
            {
                var credential = new CREDENTIAL
                {
                    Type = CRED_TYPE_GENERIC,
                    TargetName = targetName,
                    UserName = userName,
                    CredentialBlobSize = (uint)blob.Length,
                    CredentialBlob = data,
                    Persist = CRED_PERSIST_LOCAL_MACHINE,
                };
                if (!CredWriteW(&credential, 0))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Windows Credential Manager didn't save the key.");
                }
            }
        }
        finally
        {
            Array.Clear(blob);
        }
    }

    internal static unsafe string? Read(string target)
    {
        if (!CredReadW(target, CRED_TYPE_GENERIC, 0, out var credential))
        {
            var error = Marshal.GetLastPInvokeError();
            return error == ERROR_NOT_FOUND ? null : throw new Win32Exception(error, "Windows Credential Manager didn't return the key.");
        }

        try
        {
            var size = (int)credential->CredentialBlobSize;
            return size == 0 ? null : Encoding.UTF8.GetString(credential->CredentialBlob, size);
        }
        finally
        {
            CredFree(credential);
        }
    }

    internal static bool Delete(string target)
    {
        if (CredDeleteW(target, CRED_TYPE_GENERIC, 0))
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();
        return error == ERROR_NOT_FOUND ? false : throw new Win32Exception(error, "Windows Credential Manager didn't delete the key.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct CREDENTIAL
    {
        public uint Flags;
        public int Type;
        public char* TargetName;
        public char* Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public byte* CredentialBlob;
        public int Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public char* TargetAlias;
        public char* UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredWriteW(CREDENTIAL* credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredReadW(string target, int type, uint flags, out CREDENTIAL* credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDeleteW(string target, int type, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredFree")]
    private static unsafe partial void CredFree(void* buffer);
}
