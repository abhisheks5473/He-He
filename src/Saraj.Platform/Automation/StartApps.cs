using System.Diagnostics;
using System.Runtime.InteropServices;
using Saraj.Core.Actions;
using Saraj.Core.Logging;

namespace Saraj.Platform.Automation;

/// <summary>
/// The apps in the Start menu (the shell's Applications folder: desktop and Store apps alike), and opening one
/// the way Start does. Read through the Shell.Application object on its own STA thread.
/// </summary>
public sealed class StartApps : IDisposable
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim gate = new(1, 1);
    private Dictionary<string, string> apps = new(StringComparer.OrdinalIgnoreCase);
    private long loadedAt;

    /// <summary>App names, read at most every two minutes.</summary>
    public async Task<IReadOnlyList<string>> NamesAsync(CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        return apps.Keys.ToList();
    }

    public async Task LaunchAsync(string name, CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        if (!apps.TryGetValue(name, out var parsingName))
        {
            throw new DesktopActionException($"{name} isn't in the Start menu any more.");
        }

        try
        {
            // Explorer opens Applications-folder items exactly as clicking them in Start does.
            using var process = Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{parsingName}") { UseShellExecute = false });
            Log.Info($"Opened {name} from the Start menu.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new DesktopActionException($"Windows couldn't open {name}: {ex.Message}", ex);
        }
    }

    public void Dispose() => gate.Dispose();

    private async Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (loadedAt != 0 && Stopwatch.GetElapsedTime(loadedAt) < CacheFor)
        {
            return;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (loadedAt != 0 && Stopwatch.GetElapsedTime(loadedAt) < CacheFor)
            {
                return;
            }

            apps = await RunOnStaAsync(Read).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            loadedAt = Stopwatch.GetTimestamp();
            Log.Info($"Start menu: {apps.Count} apps.");
        }
        catch (TimeoutException)
        {
            throw new DesktopActionException("Windows took too long to list the Start menu apps. Try windows_search instead.");
        }
        finally
        {
            gate.Release();
        }
    }

    private static Dictionary<string, string> Read()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var shellType = Type.GetTypeFromProgID("Shell.Application") ?? throw new DesktopActionException("The Windows shell isn't available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            foreach (var item in folder.Items())
            {
                string name = item.Name;
                string path = item.Path;
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(path))
                {
                    result.TryAdd(name.Trim(), path);
                }

                Marshal.FinalReleaseComObject(item);
            }

            Marshal.FinalReleaseComObject(folder);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }

        return result;
    }

    private static Task<T> RunOnStaAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception ex) when (ex is COMException or DesktopActionException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                done.SetException(new DesktopActionException($"Couldn't read the Start menu apps: {ex.Message}", ex));
            }
        })
        {
            IsBackground = true,
            Name = "Saraj Start menu reader",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}
