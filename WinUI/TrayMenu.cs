using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace BatteryDisplay;

internal sealed class TrayMenu : Forms.ContextMenuStrip
{
    private readonly TrayController controller;
    private readonly Action<Action> dispatch;
    private readonly List<Drawing.Bitmap> icons = [];
    private readonly Drawing.Font menuFont = new("Segoe UI", 10.5f);
    private static readonly Forms.ToolStripRenderer systemRenderer = new Forms.ToolStripSystemRenderer();
    private static readonly Forms.ToolStripRenderer lightRenderer = new Forms.ToolStripProfessionalRenderer();
    private static readonly Forms.ToolStripRenderer darkRenderer = new DarkMenuRenderer();

    public TrayMenu(TrayController controller, Action hideHover, Action<Action> dispatch)
    {
        this.controller = controller;
        this.dispatch = dispatch;
        Font = menuFont;
        ShowCheckMargin = true;
        ConfigurePopup(this);
        Opening += (_, e) =>
        {
            hideHover();
            Rebuild();
            e.Cancel = false;
        };
    }

    private void Rebuild()
    {
        foreach (var oldItem in Items.Cast<Forms.ToolStripItem>().ToArray()) oldItem.Dispose();
        DisposeIcons();
        bool dark = controller.Preferences.Theme == "Dark"
            || controller.Preferences.Theme == "System" && new Windows.UI.ViewManagement.UISettings()
                .GetColorValue(Windows.UI.ViewManagement.UIColorType.Background).R < 128;
        Renderer = Forms.SystemInformation.HighContrast ? systemRenderer : dark ? darkRenderer : lightRenderer;
        ForeColor = Forms.SystemInformation.HighContrast ? Drawing.SystemColors.MenuText
            : dark ? Drawing.Color.WhiteSmoke : Drawing.Color.FromArgb(32, 32, 32);
        int imageSize = Scale(this, 20);
        ImageScalingSize = new Drawing.Size(imageSize, imageSize);

        Items.Add(Item("打开主面板", controller.ShowDashboard, "\uE8A7"));
        Items.Add(Item("刷新电量", controller.Refresh, "\uE72C"));
        var devices = Submenu("显示的设备", "\uE772");
        foreach (var device in controller.ManagedDevices)
        {
            string label = $"{device.DisplayName} — {device.TooltipLevel}".Replace("&", "&&");
            devices.DropDownItems.Add(Toggle(label,
                !controller.Preferences.HiddenDevices.Contains(device.Id), enabled => controller.ToggleDevice(device.Id, enabled)));
        }
        if (devices.DropDownItems.Count == 0)
            devices.DropDownItems.Add(new Forms.ToolStripMenuItem("暂无在线设备") { Enabled = false });
        Items.Add(devices);
        Items.Add(Item("设备开关与排序…", controller.ShowDeviceManagement, "\uE8CB"));
        Items.Add(new Forms.ToolStripSeparator());
        Items.Add(Toggle("开机启动", TrayController.StartupEnabled(), controller.SetStartup));

        var iconStyles = Submenu("托盘图标样式", "\uEA3A");
        foreach (var (label, value) in new[] { ("分段圆环", "Segmented"), ("同心圆环", "Concentric"), ("环形点阵", "DotRing") })
        {
            iconStyles.DropDownItems.Add(Choice(label, controller.Preferences.EffectiveTrayIconStyle == value, () =>
            {
                controller.Preferences.SetTrayIconStyle(value);
                controller.Save();
            }));
        }
        iconStyles.DropDownItems.Add(new Forms.ToolStripSeparator());
        iconStyles.DropDownItems.Add(Toggle("同心圆环分色", controller.Preferences.ConcentricColorRings, enabled =>
        {
            controller.Preferences.ConcentricColorRings = enabled;
            controller.Save();
        }));
        Items.Add(iconStyles);

        Items.Add(Toggle("与官方驱动电量一致", controller.Preferences.PreferVendorDisplay, enabled =>
        {
            controller.Preferences.PreferVendorDisplay = enabled;
            controller.Save();
        }));
        Items.Add(Toggle("低电量提醒", controller.Preferences.LowBatteryAlerts, controller.SetLowBatteryAlerts));

        var appearance = Submenu("外观", "\uE790");
        foreach (var (label, value) in new[] { ("跟随系统", "System"), ("浅色", "Light"), ("深色", "Dark") })
        {
            appearance.DropDownItems.Add(Choice(label, controller.Preferences.Theme == value, () =>
            {
                controller.Preferences.Theme = value;
                controller.Save();
            }));
        }
        Items.Add(appearance);
        Items.Add(Item("更多设置", controller.ShowSettings, "\uE713"));
        Items.Add(Item("支持设备", controller.ShowSupport, "\uE946"));
        Items.Add(Item("检查更新…", controller.CheckForUpdates, "\uE895"));
        Items.Add(new Forms.ToolStripSeparator());
        Items.Add(Item("退出", controller.Quit, "\uE7E8"));
    }

    private Forms.ToolStripMenuItem Submenu(string title, string glyph)
    {
        var item = MenuItem(title, glyph);
        item.DropDown.Renderer = Renderer;
        item.DropDown.Font = menuFont;
        ConfigurePopup(item.DropDown);
        return item;
    }

    private Forms.ToolStripMenuItem Item(string title, Action action, string? glyph = null)
    {
        var item = MenuItem(title, glyph);
        item.Click += (_, _) => dispatch(action);
        return item;
    }

    private Forms.ToolStripMenuItem Choice(string title, bool selected, Action action)
    {
        var item = Item(title, action);
        item.Checked = selected;
        return item;
    }

    private Forms.ToolStripMenuItem Toggle(string title, bool selected, Action<bool> action) =>
        Choice(title, selected, () => action(!selected));

    private Forms.ToolStripMenuItem MenuItem(string title, string? glyph)
    {
        var item = new Forms.ToolStripMenuItem(title)
        {
            Padding = new Forms.Padding(0, Scale(this, 5), Scale(this, 10), Scale(this, 5))
        };
        if (glyph is null) return item;
        int size = ImageScalingSize.Width;
        var bitmap = new Drawing.Bitmap(size, size);
        icons.Add(bitmap);
        using var graphics = Drawing.Graphics.FromImage(bitmap);
        graphics.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Drawing.Font("Segoe Fluent Icons", size * .85f, Drawing.GraphicsUnit.Pixel);
        using var brush = new Drawing.SolidBrush(ForeColor);
        using var format = new Drawing.StringFormat
        {
            Alignment = Drawing.StringAlignment.Center,
            LineAlignment = Drawing.StringAlignment.Center
        };
        graphics.DrawString(glyph, font, brush, new Drawing.RectangleF(0, 0, size, size), format);
        item.Image = bitmap;
        return item;
    }

    private static int Scale(Forms.Control control, int size) => (int)Math.Round(size * control.DeviceDpi / 96d);

    private static void ConfigurePopup(Forms.ToolStripDropDown popup)
    {
        popup.DropShadowEnabled = false;
        popup.SizeChanged += (_, _) => ApplyCorners(popup);
        popup.Opened += (_, _) => ApplyCorners(popup);
    }

    private static void ApplyCorners(Forms.ToolStripDropDown popup)
    {
        int diameter = Math.Min(Scale(popup, 16), Math.Min(popup.Width, popup.Height));
        if (diameter <= 0 || Forms.SystemInformation.HighContrast)
        {
            popup.Region = null;
            return;
        }
        using var outline = new Drawing2D.GraphicsPath();
        outline.AddArc(0, 0, diameter, diameter, 180, 90);
        outline.AddArc(popup.Width - diameter, 0, diameter, diameter, 270, 90);
        outline.AddArc(popup.Width - diameter, popup.Height - diameter, diameter, diameter, 0, 90);
        outline.AddArc(0, popup.Height - diameter, diameter, diameter, 90, 90);
        outline.CloseFigure();
        popup.Region = new Drawing.Region(outline);
    }

    private void DisposeIcons()
    {
        foreach (var icon in icons) icon.Dispose();
        icons.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        DisposeIcons();
        menuFont.Dispose();
    }

    private sealed class DarkMenuRenderer() : Forms.ToolStripProfessionalRenderer(new DarkMenuColors())
    {
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Drawing.Color.WhiteSmoke : Drawing.Color.Silver;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Drawing.Color.WhiteSmoke;
            base.OnRenderArrow(e);
        }
    }

    private sealed class DarkMenuColors : Forms.ProfessionalColorTable
    {
        private static readonly Drawing.Color surface = Drawing.Color.FromArgb(40, 40, 40);
        private static readonly Drawing.Color highlighted = Drawing.Color.FromArgb(65, 65, 65);
        public override Drawing.Color ToolStripDropDownBackground => surface;
        public override Drawing.Color ImageMarginGradientBegin => surface;
        public override Drawing.Color ImageMarginGradientMiddle => surface;
        public override Drawing.Color ImageMarginGradientEnd => surface;
        public override Drawing.Color MenuItemSelected => highlighted;
        public override Drawing.Color MenuItemBorder => highlighted;
        public override Drawing.Color MenuBorder => Drawing.Color.FromArgb(78, 78, 78);
        public override Drawing.Color SeparatorDark => MenuBorder;
        public override Drawing.Color SeparatorLight => surface;
    }
}
