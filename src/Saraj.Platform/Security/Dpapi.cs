using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Saraj.Core.Logging;
using Saraj.Core.Memory;

namespace Saraj.Platform.Security;

/// <summary>
/// Windows Data Protection (DPAPI): encrypts data so that only your Windows account on this PC can read it back.
/// </summary>
public static unsafe partial class Dpapi
{
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    public static byte[] Protect(byte[] data, string purpose) => Transform(data, purpose, protect: true);

    /// <exception cref="CryptographicException">The data was changed, or belongs to another account or purpose.</exception>
    public static byte[] Unprotect(byte[] data, string purpose) => Transform(data, purpose, protect: false);

    private static byte[] Transform(byte[] data, string purpose, bool protect)
    {
        ArgumentNullException.ThrowIfNull(data);
        var entropy = Encoding.UTF8.GetBytes("Saraj:" + purpose);
        fixed (byte* input = data)
        fixed (byte* salt = entropy)
        {
            var inBlob = new DataBlob { Size = data.Length, Data = (IntPtr)input };
            var saltBlob = new DataBlob { Size = entropy.Length, Data = (IntPtr)salt };
            var ok = protect
                ? CryptProtectData(ref inBlob, IntPtr.Zero, ref saltBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref saltBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob);
            if (!ok)
            {
                throw new CryptographicException(protect ? "Windows couldn't encrypt the data." : "Windows couldn't decrypt the data.", new Win32Exception(Marshal.GetLastPInvokeError()));
            }

            try
            {
                var result = new byte[outBlob.Size];
                Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
                return result;
            }
            finally
            {
                LocalFree(outBlob.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob dataOut);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr memory);
}

/// <summary>Saraj's memory on disk: %LOCALAPPDATA%\Saraj\memory.dat, encrypted with DPAPI for your account.</summary>
public static class MemoryFile
{
    private const string Purpose = "memory-v1";

    /// <summary>Loads the memory. A missing file is an empty memory; an unreadable one is set aside and starts empty.</summary>
    public static MemoryBook Load(string path)
    {
        if (!File.Exists(path))
        {
            return new MemoryBook();
        }

        try
        {
            var json = Encoding.UTF8.GetString(Dpapi.Unprotect(File.ReadAllBytes(path), Purpose));
            var book = MemoryBook.FromJson(json);
            Log.Info($"Memory loaded: {book.Entries.Count} entries.");
            return book;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            // Copied from another PC or account, or damaged: keep it aside rather than lose it silently.
            var aside = path + ".unreadable";
            Log.Warn($"Saraj's memory couldn't be read ({ex.Message}); starting empty and keeping the old file as {Path.GetFileName(aside)}.");
            TryMove(path, aside);
            return new MemoryBook();
        }
    }

    /// <summary>Saves the memory: written to a temporary file first, then swapped in.</summary>
    public static void Save(MemoryBook book, string path)
    {
        ArgumentNullException.ThrowIfNull(book);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (book.Entries.Count == 0)
        {
            Delete(path);
            return;
        }

        var temp = path + ".tmp";
        File.WriteAllBytes(temp, Dpapi.Protect(Encoding.UTF8.GetBytes(book.ToJson()), Purpose));
        File.Move(temp, path, overwrite: true);
    }

    public static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
