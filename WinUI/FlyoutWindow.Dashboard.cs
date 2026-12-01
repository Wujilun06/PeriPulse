using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BatteryDisplay;

internal sealed partial class FlyoutWindow
{
    private Button? dashboardRefresh;
    private TextBlock? dashboardRefreshStatus;
    private string? historyDevice;
    private DateTimeOffset? renderedHistoryAt;

    private void SelectDashboardPage(string destination)
    {
        navigation.Clear();
        page = destination;
        UpdateView();
    }

    private void BuildDashboardHeader()
    {
        string? menuPage = page switch
        {
            "overview" or "mouse" or "keyboard" or "headset" or "controller" or "history" or "settings" or "diagnostics" => page,
            "battery-alerts" or "manage" => "settings",
            "support" or "updates" => "diagnostics",
            _ => navigation.FirstOrDefault()
        };
        dashboardShell!.SelectDestination(menuPage ?? "overview");
        string title = page switch
        {
            "overview" => "设备总览", "mouse" => "鼠标", "keyboard" => "键盘", "headset" => "耳机", "controller" => "手柄",
            "history" => "电量历史", "settings" => "设置", "manage" => "设备显示与排序", "battery-alerts" => "低电量提醒",
            "diagnostics" => "诊断与关于", "support" => "支持设备", "updates" => "软件更新",
            _ => "设备详情"
        };
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var heading = new StackPanel { Spacing = 3 };
        if (navigation.Count > 0)
        {
            var back = new Button { Content = "←  返回" };
            back.Click += (_, _) => GoBack();
            heading.Children.Add(back);
        }
        if (controller.IsPreview) heading.Children.Add(new TextBlock { Text = "预览数据", FontSize = 12, Foreground = chargingBrush });
        heading.Children.Add(new TextBlock { Text = title, FontSize = 30, FontWeight = FontWeights.SemiBold });
        dashboardRefreshStatus = new TextBlock { FontSize = 12, Opacity = .72, TextWrapping = TextWrapping.Wrap };
        heading.Children.Add(dashboardRefreshStatus);
        row.Children.Add(heading);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
        dashboardRefresh = IconButton("\uE72C", "刷新电量", controller.Refresh);
        actions.Children.Add(dashboardRefresh);
        if (page != "settings") actions.Children.Add(IconButton("\uE713", "打开设置", ShowSettings));
        Grid.SetColumn(actions, 1);
        row.Children.Add(actions);
        header.Children.Add(row);
        UpdateDashboardHeader();
    }

    private void UpdateDashboardHeader()
    {
        if (dashboardRefresh is not null) dashboardRefresh.IsEnabled = !controller.Refreshing;
        if (dashboardRefreshStatus is not null)
            dashboardRefreshStatus.Text = controller.Refreshing ? "正在刷新电量…"
                : controller.Error ?? (controller.Updated is { } time ? $"最近扫描 {time.ToLocalTime():HH:mm:ss}" : "等待设备扫描");
    }

    private void BuildDashboardDevices()
    {
        if (deviceBrowser is null)
        {
            deviceBrowser = new DashboardDevices();
            deviceBrowser.DeviceInvoked += id => Navigate(DevicePagePrefix + id);
            deviceBrowser.RefreshRequested += controller.Refresh;
            deviceBrowser.DiagnosticsRequested += ShowDiagnostics;
        }
        UpdateDashboardDevices();
        body.Children.Add(deviceBrowser);
    }

    private void UpdateDashboardDevices()
    {
        deviceBrowser?.Update(page, controller.PresentedDevices, controller.Preferences, controller.ScanFailed);
    }

    private void BuildHistoryPage()
    {
        renderedHistoryAt = controller.Updated;
        var preferences = controller.Preferences;
        var available = controller.JournalDevices
            .GroupBy(device => preferences.ResolveCanonicalId(device.Id), StringComparer.Ordinal)
            .Select(group => (Id: group.Key, Name: preferences.DeviceAliases.GetValueOrDefault(group.Key)
                ?? group.FirstOrDefault(device => device.Id == group.Key)?.Name ?? group.First().Name))
            .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (available.Length == 0)
        {
            body.Children.Add(Card(new TextBlock { Text = "暂无电量历史。取得有效百分比后会自动开始记录。", TextWrapping = TextWrapping.Wrap }));
            return;
        }
        int index = Array.FindIndex(available, device => device.Id == historyDevice);
        if (index < 0) index = 0;
        historyDevice = available[index].Id;
        var selector = new ComboBox { Header = "设备", ItemsSource = available.Select(device => device.Name).ToArray(), SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch };
        var range = new ComboBox { Header = "时间范围", ItemsSource = new[] { "最近 24 小时", "最近 7 天" },
            SelectedIndex = historyWindow <= TimeSpan.FromDays(1) ? 0 : 1 };
        var choices = new Grid { ColumnSpacing = 12 };
        choices.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        choices.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        choices.Children.Add(selector);
        Grid.SetColumn(range, 1);
        choices.Children.Add(range);
        body.Children.Add(choices);
        var export = new Button { Content = "导出当前范围 CSV" };
        var exportStatus = new TextBlock { FontSize = 12, Opacity = .72, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(export);
        body.Children.Add(exportStatus);
        var chart = new StackPanel { Spacing = 8 };
        body.Children.Add(Card(chart));
        BatterySample[] exportSamples = [];
        bool exportPending = false;
        void ShowHistory()
        {
            if (selector.SelectedIndex < 0 || range.SelectedIndex < 0) return;
            string id = available[selector.SelectedIndex].Id;
            historyDevice = id;
            historyWindow = TimeSpan.FromDays(range.SelectedIndex == 0 ? 1 : 7);
            var samples = controller.MergedSamplesFor(id).ToArray();
            var start = DateTimeOffset.Now - historyWindow;
            exportSamples = samples.Where(sample => sample.Time >= start).ToArray();
            export.IsEnabled = !controller.IsPreview && !exportPending && exportSamples.Length > 0;
            exportStatus.Text = controller.IsPreview ? "预览使用示例数据。" : "";
            chart.Children.Clear();
            chart.Children.Add(BuildHistoryChart(samples, preferences.PreferVendorDisplay, historyWindow, preferences.LowBatteryThresholdFor(id)));
            chart.Children.Add(DeviceDetailLink(id, available[selector.SelectedIndex].Name, 13));
        }
        selector.SelectionChanged += (_, _) => ShowHistory();
        range.SelectionChanged += (_, _) => ShowHistory();
        export.Click += async (_, _) =>
        {
            exportPending = true;
            export.IsEnabled = false;
            var samples = exportSamples;
            bool preferVendor = preferences.PreferVendorDisplay;
            try
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "peripulse-battery-history" };
                picker.FileTypeChoices.Add("CSV", new List<string> { ".csv" });
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                var file = await picker.PickSaveFileAsync();
                if (file is null) return;
                var csv = new System.Text.StringBuilder("time,battery_percent,charging,starts_segment\r\n");
                foreach (var sample in samples)
                    csv.Append(System.Globalization.CultureInfo.InvariantCulture,
                        $"{sample.Time.ToLocalTime():O},{sample.Level(preferVendor)},{sample.Charging},{sample.StartsSegment}\r\n");
                await Windows.Storage.FileIO.WriteTextAsync(file, csv.ToString());
                exportStatus.Text = "已导出所选时间范围。";
            }
            catch (Exception ex) { exportStatus.Text = "CSV 导出失败：" + ex.Message; }
            finally
            {
                exportPending = false;
                export.IsEnabled = exportSamples.Length > 0;
            }
        };
        ShowHistory();
    }

    private void BuildDashboardDeviceControls(string id)
    {
        var preferences = controller.Preferences;
        var threshold = new NumberBox
        {
            Minimum = 10, Maximum = 50, SmallChange = 1, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Value = preferences.LowBatteryThresholdFor(id), MinWidth = 100,
            IsEnabled = preferences.DeviceAlertThresholds.ContainsKey(id)
        };
        AutomationProperties.SetName(threshold, "设备提醒阈值");
        threshold.ValueChanged += (_, args) =>
        {
            if (!threshold.IsEnabled || double.IsNaN(args.NewValue)) return;
            controller.SetDeviceAlertThreshold(id, (int)Math.Round(args.NewValue));
        };
        body.Children.Add(SectionLabel("显示与提醒"));
        body.Children.Add(SettingsGroup(
            ToggleSetting("\uE8A7", "在主面板显示", null, !preferences.DashboardHiddenDevices.Contains(id),
                value => controller.ToggleDashboardDevice(id, value)),
            ToggleSetting("\uE718", "在托盘显示", null, !preferences.HiddenDevices.Contains(id),
                value => controller.ToggleDevice(id, value)),
            ToggleSetting("\uE7E7", "设备低电量提醒", "需同时开启全局提醒", preferences.DeviceAlertsEnabled(id),
                value => controller.SetDeviceAlertsEnabled(id, value)),
            ToggleSetting("\uE9E9", "自定义提醒阈值", $"关闭时使用全局 {preferences.LowBatteryThreshold}%", threshold.IsEnabled,
                value =>
                {
                    if (value) threshold.Value = preferences.LowBatteryThresholdFor(id);
                    threshold.IsEnabled = value;
                    controller.SetDeviceAlertThreshold(id, value ? (int)threshold.Value : null);
                }),
            SettingsRow("\uE815", "提醒阈值（%）", "允许 10–50%", threshold)));
    }
}
