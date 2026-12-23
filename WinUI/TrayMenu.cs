using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace BatteryDisplay;

internal sealed class TrayMenu : Forms.ContextMenuStrip
{
    private readonly TrayController controller;
    private readonly Action<Action> dispatch;
    private static readonly Forms.ToolStripRenderer systemRenderer = new Forms.ToolStripSystemRenderer();
    private static readonly Forms.ToolStripRenderer lightRenderer = new Forms.ToolStripProfessionalRenderer();
    private static readonly Forms.ToolStripRenderer darkRenderer = new DarkMenuRenderer();

    public TrayMenu(TrayController controller, Action hideHover, Action<Action> dispatch)
    {
        this.controller = controller;
        this.dispatch = dispatch;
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
        bool dark = controller.Preferences.Theme == "Dark"
            || controller.Preferences.Theme == "System" && new Windows.UI.ViewManagement.UISettings()
                .GetColorValue(Windows.UI.ViewManagement.UIColorType.Background).R < 128;
        Renderer = Forms.SystemInformation.HighContrast ? systemRenderer : dark ? darkRenderer : lightRenderer;

        Items.Add(Item("打开主面板", controller.ShowDashboard));
        Items.Add(Item("刷新电量", controller.Refresh));
        var devices = Submenu("显示的设备");
        foreach (var device in controller.ManagedDevices)
        {
            string label = $"{device.DisplayName} — {device.TooltipLevel}".Replace("&", "&&");
            devices.DropDownItems.Add(Toggle(label,
                !controller.Preferences.HiddenDevices.Contains(device.Id), enabled => controller.ToggleDevice(device.Id, enabled)));
        }
        if (devices.DropDownItems.Count == 0)
            devices.DropDownItems.Add(new Forms.ToolStripMenuItem("暂无在线设备") { Enabled = false });
        Items.Add(devices);
        Items.Add(Item("设备开关与排序…", controller.ShowDeviceManagement));
        Items.Add(new Forms.ToolStripSeparator());
        Items.Add(Toggle("开机启动", TrayController.StartupEnabled(), controller.SetStartup));

        var iconStyles = Submenu("托盘图标样式");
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

        var appearance = Submenu("外观");
        foreach (var (label, value) in new[] { ("跟随系统", "System"), ("浅色", "Light"), ("深色", "Dark") })
        {
            appearance.DropDownItems.Add(Choice(label, controller.Preferences.Theme == value, () =>
            {
                controller.Preferences.Theme = value;
                controller.Save();
            }));
        }
        Items.Add(appearance);
        Items.Add(Item("更多设置", controller.ShowSettings));
        Items.Add(Item("支持设备", controller.ShowSupport));
        Items.Add(Item("检查更新…", controller.CheckForUpdates));
        Items.Add(new Forms.ToolStripSeparator());
        Items.Add(Item("退出", controller.Quit));
    }

    private Forms.ToolStripMenuItem Submenu(string title)
    {
        var item = new Forms.ToolStripMenuItem(title);
        item.DropDown.Renderer = Renderer;
        return item;
    }

    private Forms.ToolStripMenuItem Item(string title, Action action)
    {
        var item = new Forms.ToolStripMenuItem(title);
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
