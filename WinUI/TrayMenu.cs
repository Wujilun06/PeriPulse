using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace BatteryDisplay;

internal sealed class TrayMenu : Window
{
    private readonly TrayController controller;
    private readonly IntPtr hwnd;
    private readonly StackPanel rows = new() { Padding = new Thickness(4) };
    private readonly ScrollViewer surface;
    private MenuFlyout? active;

    public TrayMenu(TrayController controller)
    {
        this.controller = controller;
        surface = new ScrollViewer
        {
            Content = rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Content = surface;
        surface.ActualThemeChanged += (_, _) => ApplyTheme();
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        NativeWindow.HideFromSwitchers(AppWindow, hwnd);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        NativeWindow.Configure(hwnd);
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated && Visible && !NativeWindow.OwnsForeground())
                Dismiss();
        };
        AppWindow.Closing += (_, e) =>
        {
            if (controller.IsQuitting) return;
            e.Cancel = true;
            Dismiss();
        };
        surface.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) { Dismiss(); e.Handled = true; }
            if (e.Key is VirtualKey.Up or VirtualKey.Down)
            {
                var buttons = rows.Children.OfType<Button>().ToArray();
                int index = Array.FindIndex(buttons, b => b.FocusState != FocusState.Unfocused);
                int direction = e.Key == VirtualKey.Up ? -1 : 1;
                buttons[(index + direction + buttons.Length) % buttons.Length].Focus(FocusState.Keyboard);
                e.Handled = true;
            }
        };
    }

    public void ShowMenu()
    {
        if (Visible) { Dismiss(); return; }
        surface.RequestedTheme = controller.Preferences.Theme switch
        {
            "Dark" => ElementTheme.Dark, "Light" => ElementTheme.Light, _ => ElementTheme.Default
        };
        ApplyTheme();
        rows.Children.Clear();
        BuildItems();
        var cursor = NativeWindow.CursorPosition();
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromPoint(new Windows.Graphics.PointInt32(cursor.X, cursor.Y),
            DisplayAreaFallback.Nearest).WorkArea;
        // Move the hidden menu onto the target monitor before converting DIPs to pixels.
        AppWindow.Move(new Windows.Graphics.PointInt32(area.X, area.Y));
        double scale = NativeWindow.Scale(hwnd);
        rows.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        int clientWidth = (int)Math.Ceiling(Math.Max(224, rows.DesiredSize.Width + 12) * scale);
        rows.Measure(new Windows.Foundation.Size(clientWidth / scale, double.PositiveInfinity));
        int clientHeight = (int)Math.Ceiling(rows.DesiredSize.Height * scale);
        AppWindow.ResizeClient(new Windows.Graphics.SizeInt32(clientWidth, clientHeight));
        int width = Math.Min(area.Width, AppWindow.Size.Width);
        int height = Math.Min(area.Height, AppWindow.Size.Height);
        int x = Math.Clamp(cursor.X - width, area.X, area.X + area.Width - width);
        int y = Math.Clamp(cursor.Y - height, area.Y, area.Y + area.Height - height);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, width, height));
        surface.ChangeView(null, 0, null, true);
        Activate();
        NativeWindow.Show(hwnd);
        rows.Children.OfType<Button>().First().Focus(FocusState.Programmatic);
    }

    private void ApplyTheme()
    {
        bool dark = surface.ActualTheme == ElementTheme.Dark;
        NativeWindow.SetDark(hwnd, dark);
        var settings = new Windows.UI.ViewManagement.UISettings();
        var background = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast
            ? settings.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background)
            : dark ? Windows.UI.Color.FromArgb(255, 40, 40, 40) : Windows.UI.Color.FromArgb(255, 249, 249, 249);
        surface.Background = new SolidColorBrush(background);
    }

    public void Dismiss()
    {
        active?.Hide();
        active = null;
        AppWindow.Hide();
    }

    private void BuildItems()
    {
        AddCommand("打开主面板", controller.ShowDashboard, "\uE8A7");
        AddCommand("刷新电量", controller.Refresh, "\uE72C");
        var devices = AddSubmenu("显示的设备", "\uE772");
        foreach (var device in controller.ManagedDevices)
        {
            string label = $"{device.DisplayName} — {device.TooltipLevel}";
            devices.Items.Add(Toggle(label,
                !controller.Preferences.HiddenDevices.Contains(device.Id), enabled => controller.ToggleDevice(device.Id, enabled)));
        }
        if (devices.Items.Count == 0)
            devices.Items.Add(new MenuFlyoutItem { Text = "暂无在线设备", IsEnabled = false });
        AddCommand("设备开关与排序…", controller.ShowDeviceManagement, "\uE8CB");
        AddSeparator();
        AddToggle("开机启动", TrayController.StartupEnabled(), controller.SetStartup);

        var iconStyles = AddSubmenu("托盘图标样式", "\uEA3A");
        foreach (var (label, value) in new[] { ("分段圆环", "Segmented"), ("同心圆环", "Concentric"), ("环形点阵", "DotRing") })
        {
            iconStyles.Items.Add(Choice(label, controller.Preferences.EffectiveTrayIconStyle == value, () =>
            {
                controller.Preferences.SetTrayIconStyle(value);
                controller.Save();
            }));
        }
        iconStyles.Items.Add(new MenuFlyoutSeparator());
        iconStyles.Items.Add(Toggle("同心圆环分色", controller.Preferences.ConcentricColorRings, enabled =>
        {
            controller.Preferences.ConcentricColorRings = enabled;
            controller.Save();
        }));

        AddToggle("与官方驱动电量一致", controller.Preferences.PreferVendorDisplay, enabled =>
        {
            controller.Preferences.PreferVendorDisplay = enabled;
            controller.Save();
        });
        AddToggle("低电量提醒", controller.Preferences.LowBatteryAlerts, controller.SetLowBatteryAlerts);

        var appearance = AddSubmenu("外观", "\uE790");
        foreach (var (label, value) in new[] { ("跟随系统", "System"), ("浅色", "Light"), ("深色", "Dark") })
        {
            appearance.Items.Add(Choice(label, controller.Preferences.Theme == value, () =>
            {
                controller.Preferences.Theme = value;
                controller.Save();
            }));
        }
        AddCommand("更多设置", controller.ShowSettings, "\uE713");
        AddCommand("支持设备", controller.ShowSupport, "\uE946");
        AddCommand("检查更新…", controller.CheckForUpdates, "\uE895");
        AddSeparator();
        AddCommand("退出", controller.Quit, "\uE7E8");
    }

    private Button AddRow(string title, string glyph, bool submenu = false)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        if (submenu)
        {
            var arrow = new FontIcon { Glyph = "\uE76C", FontSize = 10 };
            Grid.SetColumn(arrow, 2);
            grid.Children.Add(arrow);
        }
        var button = new Button
        {
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = grid, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 5, 10, 5), MinHeight = 34, CornerRadius = new CornerRadius(4)
        };
        AutomationProperties.SetName(button, title);
        if (!submenu) button.PointerEntered += (_, _) => active?.Hide();
        rows.Children.Add(button);
        return button;
    }

    private void AddSeparator() => rows.Children.Add(new MenuFlyoutSeparator { Height = 4, MinHeight = 0 });

    private void AddCommand(string title, Action action, string glyph)
    {
        AddRow(title, glyph).Click += (_, _) => InvokeCommand(action);
    }

    private void InvokeCommand(Action action)
    {
        Dismiss();
        DispatcherQueue.TryEnqueue(() => { if (!controller.IsQuitting) action(); });
    }

    private void AddToggle(string title, bool selected, Action<bool> action)
    {
        AddCommand(title, () => action(!selected), selected ? "\uE73E" : "");
    }

    private MenuFlyout AddSubmenu(string title, string glyph)
    {
        var button = AddRow(title, glyph, submenu: true);
        var flyout = new MenuFlyout { ShouldConstrainToRootBounds = false, Placement = FlyoutPlacementMode.RightEdgeAlignedTop };
        flyout.Closed += (_, _) => { if (active == flyout) active = null; };
        void Open()
        {
            if (active == flyout) return;
            active?.Hide();
            active = flyout;
            flyout.ShowAt(button);
        }
        button.Click += (_, _) => Open();
        button.PointerEntered += (_, _) => Open();
        button.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Right) { Open(); e.Handled = true; }
        };
        return flyout;
    }

    private ToggleMenuFlyoutItem Choice(string title, bool selected, Action action)
    {
        var item = new ToggleMenuFlyoutItem { Text = title, IsChecked = selected };
        item.Click += (_, _) => InvokeCommand(action);
        return item;
    }

    private ToggleMenuFlyoutItem Toggle(string title, bool selected, Action<bool> action) =>
        Choice(title, selected, () => action(!selected));
}
