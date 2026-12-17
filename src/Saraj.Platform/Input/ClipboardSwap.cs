using System.Runtime.InteropServices;
using Saraj.Core.Actions;
using Saraj.Core.Logging;
using Saraj.Platform.Native;

namespace Saraj.Platform.Input;

/// <summary>
/// Puts Saraj's text on the clipboard for a paste and puts yours back afterwards. Saraj's text is marked so
/// Windows keeps it out of clipboard history (Win+V) and cloud clipboard sync. Your clipboard is saved format by
/// format as memory blocks, which covers text, rich text, HTML, images (as DIB) and copied files; formats held as
/// other kinds of handles (rare, such as metafiles) can't be saved and are dropped.
/// </summary>
public sealed class ClipboardSwap : IAsyncDisposable
{
    private static readonly uint ExcludeFromMonitoring = NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint IncludeInHistory = NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint UploadToCloud = NativeMethods.RegisterClipboardFormat("CanUploadToCloudClipboard");

    /// <summary>Formats that are handles but not memory blocks (bitmaps, palettes, metafiles, owner display).</summary>
    private static readonly HashSet<uint> NotMemory = [2 /* CF_BITMAP */, 3 /* CF_METAFILEPICT */, 9 /* CF_PALETTE */, 14 /* CF_ENHMETAFILE */, 0x80 /* CF_OWNERDISPLAY */, 0x82 /* CF_DSPBITMAP */, 0x8E /* CF_DSPENHMETAFILE */, 0x83 /* CF_DSPMETAFILEPICT */];

    private readonly List<(uint Format, byte[] Data)> saved;
    private bool restored;

    private ClipboardSwap(List<(uint Format, byte[] Data)> saved)
    {
        this.saved = saved;
    }

    /// <summary>Saves your clipboard, then puts <paramref name="text"/> on it, kept out of history.</summary>
    public static async Task<ClipboardSwap> PutAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        await OpenAsync(cancellationToken).ConfigureAwait(false);
        List<(uint, byte[])> saved;
        try
        {
            saved = Save();
            Write([(NativeMethods.CF_UNICODETEXT, Utf16(text))]);
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }

        return new ClipboardSwap(saved);
    }

    /// <summary>Puts your own clipboard back (also kept out of history, since it's already in it once).</summary>
    public async ValueTask DisposeAsync()
    {
        if (restored)
        {
            return;
        }

        restored = true;
        try
        {
            await OpenAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (DesktopActionException ex)
        {
            Log.Warn($"Couldn't put the clipboard back: {ex.Message}");
            return;
        }

        try
        {
            Write(saved);
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>Another app may hold the clipboard for a moment; retry briefly.</summary>
    private static async Task OpenAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                return;
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }

        throw new DesktopActionException("Another app is holding the clipboard, so Saraj couldn't paste. Try type_text instead.");
    }

    private static List<(uint, byte[])> Save()
    {
        var result = new List<(uint, byte[])>();
        uint format = 0;
        while ((format = NativeMethods.EnumClipboardFormats(format)) != 0)
        {
            if (NotMemory.Contains(format) || format == ExcludeFromMonitoring || format == IncludeInHistory || format == UploadToCloud)
            {
                continue;
            }

            var handle = NativeMethods.GetClipboardData(format);
            if (handle == IntPtr.Zero)
            {
                continue;
            }

            var size = (int)NativeMethods.GlobalSize(handle);
            var source = NativeMethods.GlobalLock(handle);
            if (size <= 0 || source == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                var copy = new byte[size];
                Marshal.Copy(source, copy, 0, size);
                result.Add((format, copy));
            }
            finally
            {
                NativeMethods.GlobalUnlock(handle);
            }
        }

        return result;
    }

    /// <summary>Replaces the clipboard's contents. The caller has it open.</summary>
    private static void Write(IEnumerable<(uint Format, byte[] Data)> items)
    {
        NativeMethods.EmptyClipboard();
        foreach (var (format, data) in items)
        {
            Set(format, data);
        }

        var zero = new byte[4];
        Set(ExcludeFromMonitoring, zero);
        Set(IncludeInHistory, zero);
        Set(UploadToCloud, zero);
    }

    private static void Set(uint format, byte[] data)
    {
        var memory = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (nuint)Math.Max(1, data.Length));
        if (memory == IntPtr.Zero)
        {
            return;
        }

        var target = NativeMethods.GlobalLock(memory);
        if (target == IntPtr.Zero)
        {
            NativeMethods.GlobalFree(memory);
            return;
        }

        Marshal.Copy(data, 0, target, data.Length);
        NativeMethods.GlobalUnlock(memory);

        // On success the clipboard owns the memory; otherwise free it here.
        if (NativeMethods.SetClipboardData(format, memory) == IntPtr.Zero)
        {
            NativeMethods.GlobalFree(memory);
        }
    }

    private static byte[] Utf16(string text)
    {
        var bytes = new byte[(text.Length + 1) * 2];
        System.Text.Encoding.Unicode.GetBytes(text, 0, text.Length, bytes, 0);
        return bytes;
    }
}
