using System.Drawing;
using System.Windows.Forms;

namespace Saraj.App.Tray;

/// <summary>Saraj colors for the tray menu.</summary>
internal sealed class SarajMenuColors : ProfessionalColorTable
{
    public static readonly Color Panel = Color.FromArgb(0x1E, 0x1B, 0x3A);
    public static readonly Color Hover = Color.FromArgb(0x3A, 0x35, 0x60);
    public static readonly Color Line = Color.FromArgb(0x3A, 0x35, 0x60);
    public static readonly Color Accent = Color.FromArgb(0xFF, 0x9F, 0x1C);
    public static readonly Color Text = Color.FromArgb(0xF4, 0xF1, 0xFF);
    public static readonly Color TextDim = Color.FromArgb(0xB3, 0xAD, 0xD3);

    public override Color ToolStripDropDownBackground => Panel;

    public override Color ImageMarginGradientBegin => Panel;

    public override Color ImageMarginGradientMiddle => Panel;

    public override Color ImageMarginGradientEnd => Panel;

    public override Color MenuBorder => Line;

    public override Color MenuItemBorder => Accent;

    public override Color MenuItemSelected => Hover;

    public override Color MenuItemSelectedGradientBegin => Hover;

    public override Color MenuItemSelectedGradientEnd => Hover;

    public override Color MenuItemPressedGradientBegin => Hover;

    public override Color MenuItemPressedGradientEnd => Hover;

    public override Color SeparatorDark => Line;

    public override Color SeparatorLight => Panel;
}
