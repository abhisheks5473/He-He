using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32;

namespace Saraj.Platform.Shell;

/// <summary>
/// Saraj in the Start menu: a shortcut in your own Start menu folder (no administrator rights needed). The zip has
/// no installer, so Settings offers this instead.
/// </summary>
public static class StartMenu
{
    public const string ShortcutName = "Saraj.lnk";

    /// <summary>%APPDATA%\Microsoft\Windows\Start Menu\Programs.</summary>
    public static string DefaultFolder => Environment.GetFolderPath(Environment.SpecialFolder.Programs);

    public static string ShortcutPath(string? folder = null) => Path.Combine(folder ?? DefaultFolder, ShortcutName);

    public static bool Exists(string? folder = null) => File.Exists(ShortcutPath(folder));

    /// <summary>Creates or replaces the shortcut, pointing at <paramref name="exePath"/>.</summary>
    public static void Create(string exePath, string? folder = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(exePath);
            link.SetWorkingDirectory(Path.GetDirectoryName(exePath) ?? "");
            link.SetDescription("Saraj: a voice and text agent that sees your screen and works your apps");
            link.SetIconLocation(exePath, 0);
            Directory.CreateDirectory(folder ?? DefaultFolder);
            ((IPersistFile)link).Save(ShortcutPath(folder), true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    public static void Remove(string? folder = null)
    {
        var path = ShortcutPath(folder);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>The program the shortcut opens, or null if there is no shortcut.</summary>
    public static string? Target(string? folder = null)
    {
        var path = ShortcutPath(folder);
        if (!File.Exists(path))
        {
            return null;
        }

        var link = (IShellLinkW)new ShellLink();
        var buffer = Marshal.AllocCoTaskMem(2 * 1024);
        try
        {
            ((IPersistFile)link).Load(path, 0);
            link.GetPath(buffer, 1024, IntPtr.Zero, 0);
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            Marshal.FreeCoTaskMem(buffer);
            Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    /// <summary>The shell's link object. Only the methods Saraj calls take real types; the rest keep their slots.</summary>
    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath(IntPtr pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);

        void GetIDList(out IntPtr ppidl);

        void SetIDList(IntPtr pidl);

        void GetDescription(IntPtr pszName, int cchMaxName);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

        void GetWorkingDirectory(IntPtr pszDir, int cchMaxPath);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

        void GetArguments(IntPtr pszArgs, int cchMaxPath);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

        void GetHotkey(out short pwHotkey);

        void SetHotkey(short wHotkey);

        void GetShowCmd(out int piShowCmd);

        void SetShowCmd(int iShowCmd);

        void GetIconLocation(IntPtr pszIconPath, int cchIconPath, out int piIcon);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

        void Resolve(IntPtr hwnd, uint fFlags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}

/// <summary>Starting Saraj when you sign in to Windows, through your own Run key (no administrator rights needed).</summary>
public static class SignInStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Saraj";

    /// <summary>The program started at sign-in, or null when Saraj isn't set to start.</summary>
    public static string? Target()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return (key?.GetValue(ValueName) as string)?.Trim('"');
    }

    public static void Set(bool on, string exePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (on)
        {
            key.SetValue(ValueName, $"\"{exePath}\"", RegistryValueKind.String);
        }
        else if (key.GetValue(ValueName) is not null)
        {
            key.DeleteValue(ValueName);
        }
    }
}
