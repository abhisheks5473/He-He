using System.Drawing;
using System.Windows.Forms;

namespace Saraj.App.Tray;

/// <summary>
/// The notification-area icon. Left-click opens the panel; right-click shows Open, Settings,
/// Send feedback and Quit.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon notifyIcon;
    private readonly ContextMenuStrip menu;
    private readonly ToolStripMenuItem openItem;
    private readonly ToolStripMenuItem screenItem;
    private readonly ToolStripMenuItem actItem;
    private readonly Icon icon;
    private readonly Font menuFont;
    private readonly Font boldFont;

    public TrayIcon()
    {
        icon = IconFactory.CreateIcon(Math.Max(16, SystemInformation.SmallIconSize.Width));
        menuFont = new Font("Segoe UI", 9.5f);
        boldFont = new Font(menuFont, FontStyle.Bold);

        menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new SarajMenuColors()) { RoundedEdges = false },
            ShowImageMargin = false,
            BackColor = SarajMenuColors.Panel,
            ForeColor = SarajMenuColors.Text,
            Font = menuFont,
        };

        openItem = AddItem("Open Saraj", () => OpenRequested?.Invoke(this, EventArgs.Empty));
        openItem.Font = boldFont;
        AddItem("Text chat…", () => ChatRequested?.Invoke(this, EventArgs.Empty));
        AddItem("Settings…", () => SettingsRequested?.Invoke(this, EventArgs.Empty));
        AddItem("How Saraj works", () => DemoRequested?.Invoke(this, EventArgs.Empty));
        AddItem("Send feedback", () => FeedbackRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());

        // Kill switches: Windows has no screen or input permission for desktop apps, so Saraj has its own.
        screenItem = AddItem("Saraj can see the screen", () => ScreenAllowedChanged?.Invoke(this, ToggleChecked(screenItem!)));
        screenItem.Checked = true;
        actItem = AddItem("Saraj can act", () => ActionsAllowedChanged?.Invoke(this, ToggleChecked(actItem!)));
        menu.Items.Add(new ToolStripSeparator());
        AddItem("Quit Saraj", () => QuitRequested?.Invoke(this, EventArgs.Empty));

        notifyIcon = new NotifyIcon
        {
            Icon = icon,
            Text = "Saraj",
            ContextMenuStrip = menu,
            Visible = true,
        };
        notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? SettingsRequested;

    public event EventHandler? FeedbackRequested;

    public event EventHandler? QuitRequested;

    public event EventHandler? ChatRequested;

    public event EventHandler? DemoRequested;

    /// <summary>The screen kill switch: false pauses all capture until it's turned back on.</summary>
    public event EventHandler<bool>? ScreenAllowedChanged;

    /// <summary>The input kill switch: the same as Settings → Actions → Let Saraj act.</summary>
    public event EventHandler<bool>? ActionsAllowedChanged;

    public void SetActionsAllowed(bool allowed) => actItem.Checked = allowed;

    public void SetHotkeyText(string? hotkey)
    {
        openItem.ShortcutKeyDisplayString = hotkey ?? string.Empty;
        notifyIcon.Text = hotkey is null ? "Saraj" : $"Saraj ({hotkey})";
    }

    public void ShowNotice(string title, string text) =>
        notifyIcon.ShowBalloonTip(10_000, title, text, ToolTipIcon.Info);

    public void Dispose()
    {
        notifyIcon.Visible = false;
        notifyIcon.Dispose();
        menu.Dispose();
        icon.Dispose();
        boldFont.Dispose();
        menuFont.Dispose();
    }

    private static bool ToggleChecked(ToolStripMenuItem item)
    {
        item.Checked = !item.Checked;
        return item.Checked;
    }

    private ToolStripMenuItem AddItem(string text, Action onClick)
    {
        var item = new ToolStripMenuItem(text) { ForeColor = SarajMenuColors.Text };
        item.Click += (_, _) => onClick();
        menu.Items.Add(item);
        return item;
    }
}
