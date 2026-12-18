using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using Saraj.Core.Actions;
using Saraj.Core.Layout;
using Saraj.Core.Logging;

namespace Saraj.Platform.Automation;

/// <summary>
/// Windows UI Automation: lists a window's controls with names, roles and positions, and acts on them directly
/// (invoke, toggle, select, expand, set a value). More reliable than clicking by position when an app supports
/// it, and it tells password fields apart. Calls run off the UI thread with time limits, because a busy app can
/// make UI Automation slow.
/// </summary>
public sealed class UiAutomation : IDisposable
{
    /// <summary>Most controls listed in one snapshot.</summary>
    public const int MaxElements = 150;

    /// <summary>Most candidates read for one named click.</summary>
    private const int MaxCandidates = 300;

    private static readonly TimeSpan SnapshotLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(3);

    /// <summary>How long a named click may spend looking for its control before clicking where the model aimed.</summary>
    private static readonly TimeSpan FindLimit = TimeSpan.FromSeconds(1.5);

    private static readonly ControlType[] Interesting =
    [
        ControlType.Button, ControlType.CheckBox, ControlType.ComboBox, ControlType.Edit, ControlType.Hyperlink,
        ControlType.ListItem, ControlType.MenuItem, ControlType.RadioButton, ControlType.Slider, ControlType.Spinner,
        ControlType.TabItem, ControlType.TreeItem, ControlType.SplitButton, ControlType.DataItem, ControlType.Document,
        ControlType.MenuBar, ControlType.ScrollBar,
    ];

    private readonly UIA3Automation automation = new()
    {
        ConnectionTimeout = TimeSpan.FromSeconds(2),
        TransactionTimeout = TimeSpan.FromSeconds(2),
    };

    private readonly Lock gate = new();
    private Dictionary<string, (AutomationElement Element, IntPtr Window)> lastSnapshot = [];

    /// <summary>Lists the controls of a top-level window. Remembers them for <see cref="InvokeAsync"/>.</summary>
    public async Task<UiSnapshot> SnapshotAsync(IntPtr window, string app, string title, CancellationToken cancellationToken)
    {
        var work = Task.Run(() => Snapshot(window, app, title), CancellationToken.None);
        try
        {
            return await work.WaitAsync(SnapshotLimit, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new DesktopActionException($"{app} took too long to list its controls. Work from the frame instead.");
        }
    }

    /// <summary>
    /// Controls on screen in <paramref name="windows"/> whose name matches <paramref name="label"/> exactly (any case),
    /// or failing that, contains one of its words. Returns what it found in time; a slow app gives an empty list, never an error.
    /// </summary>
    public async Task<IReadOnlyList<UiElement>> FindNamedAsync(IReadOnlyList<IntPtr> windows, string label, CancellationToken cancellationToken)
    {
        var work = Task.Run(() => FindNamed(windows, label), CancellationToken.None);
        try
        {
            return await work.WaitAsync(FindLimit, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Log.Info("UI Automation was too slow to find a click's target.");
            return [];
        }
    }

    /// <summary>The window a remembered control belongs to.</summary>
    public IntPtr WindowOf(string id)
    {
        lock (gate)
        {
            return lastSnapshot.TryGetValue(id, out var entry) ? entry.Window : IntPtr.Zero;
        }
    }

    public bool IsPassword(string id)
    {
        AutomationElement? element;
        lock (gate)
        {
            element = lastSnapshot.TryGetValue(id, out var entry) ? entry.Element : null;
        }

        return element is not null && Safe(() => element.Properties.IsPassword.ValueOrDefault, false);
    }

    public async Task<string> InvokeAsync(string id, UiVerb verb, string? value, CancellationToken cancellationToken)
    {
        AutomationElement? element;
        lock (gate)
        {
            element = lastSnapshot.TryGetValue(id, out var entry) ? entry.Element : null;
        }

        if (element is null)
        {
            throw new DesktopActionException($"There's no control {id} in the latest ui_snapshot. Take a new snapshot.");
        }

        var work = Task.Run(() => Invoke(element, id, verb, value), CancellationToken.None);
        try
        {
            return await work.WaitAsync(CallLimit, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new DesktopActionException($"The app didn't respond to {verb} on {id} in time. Check the next frame; it may still have happened.");
        }
    }

    /// <summary>The focused control: its role, name, password flag and selected text (never for password fields).</summary>
    public async Task<(string? Role, string? Name, bool IsPassword, string? Selection)> FocusAsync(CancellationToken cancellationToken)
    {
        var work = Task.Run(Focus, CancellationToken.None);
        try
        {
            return await work.WaitAsync(CallLimit, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return (null, null, false, null);
        }
    }

    /// <summary>Whether the focused control is a password field, quickly (false if UI Automation doesn't answer).</summary>
    public bool FocusedIsPassword() => Focused().IsPassword;

    /// <summary>The focused control's name, role and password flag, quickly (empty if UI Automation doesn't answer in a second).</summary>
    public (string? Name, string? Role, bool IsPassword) Focused() => Within(() =>
    {
        var focused = automation.FocusedElement();
        return focused is null
            ? (null, null, false)
            : (Safe(() => focused.Name, null), Role(Safe(() => focused.ControlType, ControlType.Unknown)), Safe(() => focused.Properties.IsPassword.ValueOrDefault, false));
    });

    /// <summary>The name and role of the control under a screen point (the one a click there would press).</summary>
    public string? NameAt(Saraj.Core.Actions.ScreenPoint point, out string? role)
    {
        var (name, found) = Within(() =>
        {
            var element = automation.FromPoint(new System.Drawing.Point(point.X, point.Y));
            return element is null ? (null, null) : (Safe(() => element.Name, null), Role(Safe(() => element.ControlType, ControlType.Unknown)));
        });
        role = found;
        return name;
    }

    /// <summary>The name and role of a control from the last snapshot.</summary>
    public (string? Name, string? Role) Describe(string id)
    {
        AutomationElement? element;
        lock (gate)
        {
            element = lastSnapshot.TryGetValue(id, out var entry) ? entry.Element : null;
        }

        return element is null ? (null, null) : Within(() => (Safe(() => element.Name, null), Role(Safe(() => element.ControlType, ControlType.Unknown))));
    }

    /// <summary>Runs a quick UI Automation read with a one-second limit; the default value if it doesn't finish.</summary>
    private static T? Within<T>(Func<T> read)
    {
        var work = Task.Run(() => Safe(read, default));
        return work.Wait(TimeSpan.FromSeconds(1)) ? work.Result : default;
    }

    public void Dispose() => automation.Dispose();

    private UiSnapshot Snapshot(IntPtr window, string app, string title)
    {
        var root = Safe(() => automation.FromHandle(window), null);
        if (root is null)
        {
            return new UiSnapshot(app, title, [], 0);
        }

        var cf = automation.ConditionFactory;
        var condition = new AndCondition(
            new PropertyCondition(automation.PropertyLibrary.Element.IsOffscreen, false),
            new OrCondition(Interesting.Select(t => (ConditionBase)cf.ByControlType(t)).ToArray()));
        var found = Safe(() => root.FindAll(TreeScope.Descendants, condition), []);
        var elements = new List<UiElement>();
        var remembered = new Dictionary<string, (AutomationElement, IntPtr)>();
        foreach (var element in found)
        {
            if (elements.Count >= MaxElements)
            {
                break;
            }

            var bounds = Safe(() => element.BoundingRectangle, default);
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                continue;
            }

            var type = Safe(() => element.ControlType, ControlType.Unknown);
            var name = Safe(() => element.Name, null) ?? "";
            var password = Safe(() => element.Properties.IsPassword.ValueOrDefault, false);
            string? value = null;
            if (!password && type is ControlType.Edit or ControlType.ComboBox or ControlType.Spinner or ControlType.Slider)
            {
                value = Safe(() => element.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault, null);
            }

            var id = $"e{elements.Count + 1}";
            elements.Add(new UiElement(
                id,
                Role(type),
                name.Trim(),
                value,
                new PixelRect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                Safe(() => element.IsEnabled, true),
                password,
                Verbs(type)));
            remembered[id] = (element, window);
        }

        lock (gate)
        {
            lastSnapshot = remembered;
        }

        return new UiSnapshot(app, title, elements, found.Length);
    }

    private List<UiElement> FindNamed(IReadOnlyList<IntPtr> windows, string label)
    {
        var name = automation.PropertyLibrary.Element.Name;
        var onScreen = new PropertyCondition(automation.PropertyLibrary.Element.IsOffscreen, false);
        var bare = TargetMatcher.StripKind(TargetMatcher.Normalize(label));
        var names = new[] { label.Trim(), bare }.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0)
        {
            return [];
        }

        var exact = new AndCondition(onScreen, names.Length == 1
            ? new PropertyCondition(name, names[0], PropertyConditionFlags.IgnoreCase)
            : new OrCondition(names.Select(n => (ConditionBase)new PropertyCondition(name, n, PropertyConditionFlags.IgnoreCase)).ToArray()));

        // Words of three letters or more, longest first; a name containing any of them is a candidate.
        var words = bare.Split(' ').Where(w => w.Length >= 3).Distinct(StringComparer.Ordinal).OrderByDescending(w => w.Length).Take(4).ToArray();
        ConditionBase? partial = words.Length == 0
            ? null
            : new AndCondition(onScreen, words.Length == 1
                ? new PropertyCondition(name, words[0], PropertyConditionFlags.IgnoreCase | PropertyConditionFlags.MatchSubstring)
                : new OrCondition(words.Select(w => (ConditionBase)new PropertyCondition(name, w, PropertyConditionFlags.IgnoreCase | PropertyConditionFlags.MatchSubstring)).ToArray()));

        var roots = windows.Distinct().Select(w => Safe(() => automation.FromHandle(w), null)).OfType<AutomationElement>().ToList();
        var found = Collect(roots, exact);
        if (found.Count == 0 && partial is not null)
        {
            found = Collect(roots, partial);
        }

        return found;
    }

    private static List<UiElement> Collect(List<AutomationElement> roots, ConditionBase condition)
    {
        var elements = new List<UiElement>();
        foreach (var root in roots)
        {
            foreach (var element in Safe(() => root.FindAll(TreeScope.Descendants, condition), []))
            {
                if (elements.Count >= MaxCandidates)
                {
                    return elements;
                }

                var bounds = Safe(() => element.BoundingRectangle, default);
                if (bounds.Width <= 0 || bounds.Height <= 0)
                {
                    continue;
                }

                var type = Safe(() => element.ControlType, ControlType.Unknown);
                elements.Add(new UiElement(
                    "",
                    Role(type),
                    (Safe(() => element.Name, null) ?? "").Trim(),
                    null,
                    new PixelRect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                    Safe(() => element.IsEnabled, true),
                    false,
                    Verbs(type)));
            }
        }

        return elements;
    }

    private static string Invoke(AutomationElement element, string id, UiVerb verb, string? value)
    {
        try
        {
            var patterns = element.Patterns;
            switch (verb)
            {
                case UiVerb.Invoke when patterns.Invoke.PatternOrDefault is { } invoke:
                    invoke.Invoke();
                    return $"Invoked {id}.";
                case UiVerb.Invoke or UiVerb.Select when patterns.SelectionItem.PatternOrDefault is { } item:
                    item.Select();
                    return $"Selected {id}.";
                case UiVerb.Invoke or UiVerb.Toggle when patterns.Toggle.PatternOrDefault is { } toggle:
                    toggle.Toggle();
                    return $"Toggled {id}; it's now {Safe(() => toggle.ToggleState.ValueOrDefault, ToggleState.Indeterminate).ToString().ToLowerInvariant()}.";
                case UiVerb.Invoke or UiVerb.Expand when patterns.ExpandCollapse.PatternOrDefault is { } expand:
                    expand.Expand();
                    return $"Expanded {id}.";
                case UiVerb.Collapse when patterns.ExpandCollapse.PatternOrDefault is { } collapse:
                    collapse.Collapse();
                    return $"Collapsed {id}.";
                case UiVerb.SetValue when patterns.Value.PatternOrDefault is { } valuePattern:
                    if (valuePattern.IsReadOnly.ValueOrDefault)
                    {
                        return $"{id} is read-only.";
                    }

                    valuePattern.SetValue(value ?? "");
                    return $"Set the value of {id} ({(value ?? "").Length} characters).";
                case UiVerb.Focus:
                    element.Focus();
                    return $"Focused {id}.";
                default:
                    throw new DesktopActionException($"{id} doesn't support {verb.ToString().ToLowerInvariant()} through UI Automation. Click it at the position ui_snapshot gave instead.");
            }
        }
        catch (COMException ex)
        {
            Log.Warn($"UI Automation {verb} failed: {ex.Message}");
            throw new DesktopActionException($"{verb} on {id} failed; the control may have gone. Take a new ui_snapshot.", ex);
        }
    }

    private (string? Role, string? Name, bool IsPassword, string? Selection) Focus()
    {
        var focused = Safe(() => automation.FocusedElement(), null);
        if (focused is null)
        {
            return (null, null, false, null);
        }

        var password = Safe(() => focused.Properties.IsPassword.ValueOrDefault, false);
        string? selection = null;
        if (!password)
        {
            selection = Safe(
                () =>
                {
                    var ranges = focused.Patterns.Text.PatternOrDefault?.GetSelection();
                    return ranges is { Length: > 0 } ? string.Join("\n", ranges.Select(r => r.GetText(2000))) : null;
                },
                null);
        }

        return (Role(Safe(() => focused.ControlType, ControlType.Unknown)), Safe(() => focused.Name, null), password, string.IsNullOrEmpty(selection) ? null : selection);
    }

    private static string Role(ControlType type) => type switch
    {
        ControlType.Edit => "edit",
        ControlType.Hyperlink => "link",
        ControlType.MenuItem => "menu item",
        ControlType.ListItem => "list item",
        ControlType.TabItem => "tab",
        ControlType.TreeItem => "tree item",
        ControlType.CheckBox => "checkbox",
        ControlType.RadioButton => "radio button",
        ControlType.ComboBox => "combo box",
        ControlType.SplitButton => "split button",
        ControlType.DataItem => "data item",
        ControlType.MenuBar => "menu bar",
        ControlType.ScrollBar => "scroll bar",
        _ => type.ToString().ToLowerInvariant(),
    };

    /// <summary>What a control of this kind usually supports; checked for real when it's used.</summary>
    private static UiVerb[] Verbs(ControlType type) => type switch
    {
        ControlType.Button or ControlType.Hyperlink or ControlType.SplitButton => [UiVerb.Invoke],
        ControlType.MenuItem => [UiVerb.Invoke, UiVerb.Expand],
        ControlType.CheckBox => [UiVerb.Toggle],
        ControlType.RadioButton or ControlType.ListItem or ControlType.TabItem or ControlType.DataItem => [UiVerb.Select],
        ControlType.TreeItem => [UiVerb.Select, UiVerb.Expand, UiVerb.Collapse],
        ControlType.ComboBox => [UiVerb.Expand, UiVerb.Collapse, UiVerb.SetValue],
        ControlType.Edit or ControlType.Spinner or ControlType.Slider => [UiVerb.SetValue, UiVerb.Focus],
        ControlType.Document => [UiVerb.Focus],
        _ => [],
    };

    /// <summary>UI Automation calls fail in many ways when an app is busy or a control disappears; treat them as "unknown".</summary>
    private static T Safe<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or TimeoutException or InvalidOperationException or ArgumentException or NotSupportedException
            or FlaUI.Core.Exceptions.PropertyNotSupportedException or FlaUI.Core.Exceptions.PatternNotSupportedException)
        {
            return fallback;
        }
    }
}
