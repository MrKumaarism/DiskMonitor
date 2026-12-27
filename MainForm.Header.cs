using System.Drawing;
using System.Windows.Forms;

namespace DiskMonitor;

// The top line of the card: icon, name, settings, close.
public partial class MainForm
{
    private const int HeaderHeight = 46;
    private const float HeaderButton = 30, HeaderIcon = 20;
    private const string SettingsName = "Settings", CloseName = "Close";

    private string hotHeader = "", pressedHeader = "";
    private Icon? headerIcon;
    private readonly ToolTip headerTip = new();

    // The signs, not the button edges, are in line with the right margin.
    private RectangleF CloseRect => new(W - Pad - HeaderButton + 9, (HeaderHeight - HeaderButton) / 2 + 2, HeaderButton, HeaderButton);
    private RectangleF SettingsRect => new(CloseRect.X - HeaderButton - 4, CloseRect.Y, HeaderButton, HeaderButton);

    private string HeaderButtonAt(PointF p) =>
        !expanded ? "" : CloseRect.Contains(p) ? CloseName : SettingsRect.Contains(p) ? SettingsName : "";

    private void HoverHeader(string name)
    {
        if (hotHeader == name) return;
        hotHeader = name;
        headerTip.SetToolTip(this, name == CloseName ? "Close (Esc)" : name);
        Invalidate();
    }

    private void PressHeader(string name, bool withKeyboard)
    {
        if (name == CloseName)
        {
            if (expanded) ToggleExpanded();
            return;
        }
        // The same menu as with a right-click, so there is one place for all settings.
        menu.Show(this, new Point(Ui.Px(SettingsRect.Right), Ui.Px(SettingsRect.Bottom + 2)), ToolStripDropDownDirection.BelowLeft);
        if (withKeyboard) menu.Items[0].Select();
    }

    private void DrawHeader(Graphics g)
    {
        using var strong = Theme.Strong(10f);
        Theme.Write(g, AppName, strong, Theme.Soft, new RectangleF(TitleLeft, 2, 220, HeaderHeight));
        foreach (RectangleF r in new[] { SettingsRect, CloseRect })
            if (hotHeader == (r == CloseRect ? CloseName : SettingsName)) Theme.Fill(g, r, 7, Theme.Raised);
        Theme.Sliders(g, SettingsRect.X + HeaderButton / 2, SettingsRect.Y + HeaderButton / 2, hotHeader == SettingsName ? Theme.Soft : Theme.Quiet);
        Theme.Cross(g, CloseRect.X + HeaderButton / 2, CloseRect.Y + HeaderButton / 2, hotHeader == CloseName ? Theme.Soft : Theme.Quiet);

        // The icon is drawn in its own pixels, not stretched.
        int size = Ui.Px(HeaderIcon);
        headerIcon ??= AppIcon.Load(size);
        if (headerIcon == null) return;
        var state = g.Save();
        g.ResetTransform();
        g.DrawIcon(headerIcon, Ui.Px(Pad), Ui.Px(2 + (HeaderHeight - HeaderIcon) / 2));
        g.Restore(state);
    }
}
