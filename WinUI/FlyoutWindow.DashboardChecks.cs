using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace BatteryDisplay;

internal sealed partial class FlyoutWindow
{
    internal async Task CaptureDashboardAsync()
    {
        ShowFlyout();
        var preferences = controller.Preferences;
        string theme = preferences.Theme;
        try
        {
            foreach (var (file, destination, appearance) in new[]
            {
                ("overview-dark", "overview", "Dark"), ("overview-light", "overview", "Light"),
                ("mouse", "mouse", "Light"), ("keyboard", "keyboard", "Light"), ("headset", "headset", "Light"),
                ("controller", "controller", "Light"), ("detail", DevicePagePrefix + "preview-mouse", "Light"),
                ("history", "history", "Light"), ("alerts", "battery-alerts", "Light"), ("settings", "settings", "Light"),
                ("diagnostics", "diagnostics", "Light")
            })
            {
                preferences.Theme = appearance;
                if (destination.StartsWith(DevicePagePrefix, StringComparison.Ordinal))
                {
                    SelectDashboardPage("overview");
                    Navigate(destination);
                }
                else if (destination == "battery-alerts")
                {
                    SelectDashboardPage("settings");
                    Navigate(destination);
                }
                else SelectDashboardPage(destination);
                UpdateView(force: true);
                await Task.Delay(360);
                await SaveViewAsync(dashboardShell!, $"winui-dashboard-{file}.png");
            }
        }
        finally { preferences.Theme = theme; }
    }

    internal async Task RunDashboardChecksAsync(HoverWindow hoverWindow, System.Windows.Forms.NotifyIcon trayIcon)
    {
        int count = 0;
        var failures = new List<string>();
        void Check(bool value, string label) { count++; if (!value) failures.Add(label); }
        ShowFlyout();
        await Task.Delay(360);
        var browser = deviceBrowser!;
        var cards = (GridView)browser.FindName("Devices");
        var search = (TextBox)browser.FindName("Search");
        var filter = (ComboBox)browser.FindName("Filter");
        var online = (TextBlock)browser.FindName("Online");
        Check(cards.Items.Count == 6 && online.Text == "5", "Overview shows six fixtures and five online devices");
        var firstCard = cards.ContainerFromIndex(0) as GridViewItem;
        var presenter = firstCard is null ? null : VisualTreeHelper.GetChild(firstCard, 0) as ListViewItemPresenter;
        var surface = firstCard?.ContentTemplateRoot as Border;
        if (surface is null && presenter is not null && VisualTreeHelper.GetChildrenCount(presenter) > 0)
            surface = VisualTreeHelper.GetChild(presenter, 0) as Border;
        Check(presenter is not null && surface is not null
            && presenter.CornerRadius == new CornerRadius(10) && surface.CornerRadius == presenter.CornerRadius
            && Math.Abs(presenter.ActualWidth - surface.ActualWidth) < 1
            && Math.Abs(presenter.ActualHeight - surface.ActualHeight) < 1,
            "Native hover background shares the card bounds and corner radius");
        Check(firstCard?.Focus(FocusState.Keyboard) == true, "Rounded device card accepts keyboard focus");
        var invoke = firstCard is null ? null : FrameworkElementAutomationPeer.CreatePeerForElement(firstCard)
            ?.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
        invoke?.Invoke();
        await Task.Delay(260);
        Check(IsDeviceDetail, "Opening a rounded card navigates to its device details");
        if (IsDeviceDetail) GoBack();
        search.Text = "G87";
        await Task.Delay(120);
        Check(cards.Items.Count == 1 && cards.Items[0] is DashboardDevice { Id: "preview-keyboard" }, "Search filters the cards by model name");
        UpdateView();
        Check(search.Text == "G87" && ReferenceEquals(browser, deviceBrowser), "Refresh preserves search and filter controls");
        search.Text = "";
        await Task.Delay(120);
        filter.SelectedIndex = 4;
        Check(cards.Items.Count == 1 && cards.Items[0] is DashboardDevice { Id: "preview-off" }, "Offline filter excludes current readings");
        filter.SelectedIndex = 0;
        SelectDashboardPage("headset");
        Check(cards.Items.Count == 2 && cards.Items.OfType<DashboardDevice>().Any(device => device.Percent is null),
            "Headset category retains devices without a percentage");
        Navigate(DevicePagePrefix + "preview-mouse");
        await Task.Delay(300);
        Check(deviceDetailStatus?.Text.Contains("读数来源", StringComparison.Ordinal) == true
            && deviceDetailHistory?.Children.Count > 1, "Detail shows reading source and history");
        GoBack();
        Check(page == "headset", "Details return to the originating category");
        SelectDashboardPage("history");
        Check(body.Children.OfType<Grid>().Any(), "History offers a device and range selector");
        SelectDashboardPage("settings");
        Check(page == "settings" && body.Children.Count >= 4, "Settings are available in the main window");
        SelectDashboardPage("diagnostics");
        Check(page == "diagnostics" && body.Children.Count >= 4, "Diagnostics and attribution are available in the main window");
        SelectDashboardPage("overview");
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(600 * NativeWindow.Scale(hwnd)), AppWindow.Size.Height));
        await Task.Delay(450);
        Check(scroll.ScrollableWidth < 1 && cards.ItemsPanelRoot is ItemsWrapGrid { ItemWidth: > 0 },
            "Compact main window reflows cards without horizontal scrolling");
        Check(await hoverWindow.CheckLayoutAsync(), "Tray hover aligns current readings and excludes offline, cached and missing readings");
        var menu = trayIcon.ContextMenuStrip!;
        hoverWindow.ShowValues(controller.TrayDevices, controller.Preferences, scanFailed: false);
        menu.Show(System.Windows.Forms.Cursor.Position);
        try
        {
            Check(menu.Visible && !hoverWindow.IsVisible && menu.Items[0].Text == "打开主面板",
                "The tray icon opens its menu directly and dismisses the battery hover card");
            Check(menu.Items[0].Image is System.Drawing.Bitmap icon
                && Enumerable.Range(0, icon.Width).Any(x => Enumerable.Range(0, icon.Height).Any(y => icon.GetPixel(x, y).A > 0))
                && (System.Windows.Forms.SystemInformation.HighContrast
                    || menu.Region is { } region && !region.IsVisible(0, 0) && region.IsVisible(menu.Width / 2, 0)),
                "The popup clips its own corners and draws the original command icons");
            var devices = (System.Windows.Forms.ToolStripMenuItem)menu.Items[2];
            devices.ShowDropDown();
            Check(devices.DropDown.Visible && devices.DropDownItems.Count > 1, "Tray device submenu lists the current devices");
            Check(System.Windows.Forms.SystemInformation.HighContrast
                || devices.DropDown.Region is { } submenuRegion && !submenuRegion.IsVisible(0, 0),
                "The device submenu also has clipped corners");
        }
        finally { menu.Close(); }
        Check(!menu.Visible, "Tray menu dismisses without leaving a window behind");
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "dashboard-self-test.json"),
            System.Text.Json.JsonSerializer.Serialize(new { Passed = failures.Count == 0, Checks = count, Failures = failures }));
        if (failures.Count > 0) Environment.ExitCode = 1;
    }
}
