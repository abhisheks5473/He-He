using System.Collections.Concurrent;
using System.Diagnostics;
using Saraj.Platform.Native;

namespace Saraj.Platform.Input;

/// <summary>
/// Tells whether a process runs at a higher integrity level than Saraj (usually: as administrator). Windows'
/// User Interface Privilege Isolation silently drops Saraj's input to such windows, so Saraj checks first and says so.
/// </summary>
public static unsafe class ProcessElevation
{
    private static readonly ConcurrentDictionary<uint, (bool Higher, long At)> Cache = new();
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);
    private static readonly Lazy<uint?> OwnLevel = new(() => LevelOf(NativeMethods.GetCurrentProcess()));

    /// <summary>Saraj's own integrity level (0x2000 medium, 0x3000 high), or null if Windows won't say.</summary>
    public static uint? SarajLevel => OwnLevel.Value;

    /// <summary>
    /// True when the process runs above Saraj's level, or can't be inspected at all (protected and system
    /// processes), since Saraj's input wouldn't reach those either.
    /// </summary>
    public static bool IsAboveSaraj(uint processId)
    {
        if (processId == (uint)Environment.ProcessId)
        {
            return false;
        }

        var now = Stopwatch.GetTimestamp();
        if (Cache.TryGetValue(processId, out var cached) && Stopwatch.GetElapsedTime(cached.At, now) < CacheFor)
        {
            return cached.Higher;
        }

        var higher = Check(processId);
        Cache[processId] = (higher, now);
        return higher;
    }

    private static bool Check(uint processId)
    {
        var process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero)
        {
            return true;
        }

        try
        {
            var level = LevelOf(process);
            return level is null || (SarajLevel is { } own && level > own);
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }

    private static uint? LevelOf(IntPtr process)
    {
        if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out var token))
        {
            return null;
        }

        try
        {
            NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, null, 0, out var needed);
            if (needed == 0)
            {
                return null;
            }

            var buffer = stackalloc byte[(int)needed];
            if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, buffer, needed, out _))
            {
                return null;
            }

            // TOKEN_MANDATORY_LABEL starts with SID_AND_ATTRIBUTES, whose first field is the SID pointer.
            var sid = *(IntPtr*)buffer;
            var count = *NativeMethods.GetSidSubAuthorityCount(sid);
            return count == 0 ? null : *NativeMethods.GetSidSubAuthority(sid, (uint)(count - 1));
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }
}
