using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BatteryDisplay;

public sealed partial class DashboardDevices : UserControl
{
    private DashboardDevice[] snapshot = [];
    private DashboardDevice[] displayed = [];
    private string category = "overview";

    public DashboardDevices()
    {
        InitializeComponent();
        Filter.SelectedIndex = 0;
        Sort.SelectedIndex = 0;
        Devices.Loaded += (_, _) => ResizeCards();
    }

    internal event Action<string>? DeviceInvoked;
    internal event Action? RefreshRequested;
    internal event Action? DiagnosticsRequested;

    internal void Update(string destination, IEnumerable<Peripheral> devices, Preferences preferences, bool scanFailed)
    {
        category = destination;
        var discovered = devices.Select(device => DashboardDevice.From(device, preferences, scanFailed)).ToArray();
        snapshot = discovered.Where(device => !preferences.DashboardHiddenDevices.Contains(device.Id)).ToArray();
        Discovered.Text = discovered.Length.ToString();
        Online.Text = discovered.Count(device => device.Online).ToString();
        WithBattery.Text = discovered.Count(device => device.Online && device.Percent.HasValue).ToString();
        Summary.Visibility = category == "overview" ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        if (Devices is null) return;
        string query = Search.Text.Trim();
        var candidates = snapshot.Where(device => category == "overview" || device.Category == category).ToArray();
        var matches = DashboardDevice.FilterAndSort(candidates, query, Filter.SelectedIndex, Sort.SelectedIndex);
        if (!matches.SequenceEqual(displayed))
        {
            displayed = matches;
            Devices.ItemsSource = displayed;
        }
        Empty.Visibility = displayed.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyMessage.Text = candidates.Length == 0
            ? category == "overview" ? "尚未发现设备。你可以刷新或查看诊断。" : "此分类暂无设备。"
            : "没有匹配设备。可调整搜索词或状态筛选。";
    }

    private void ResizeCards()
    {
        if (Devices.ItemsPanelRoot is not ItemsWrapGrid panel || Devices.ActualWidth < 1) return;
        // Reserve space for the GridView viewport padding and fractional display scaling.
        double width = Math.Max(1, Devices.ActualWidth - 12);
        int columns = Math.Clamp((int)(width / 265), 1, 3);
        panel.ItemWidth = Math.Floor(width / columns);
    }

    private void OnGridSizeChanged(object sender, SizeChangedEventArgs args) => ResizeCards();
    private void OnOptionsChanged(object sender, SelectionChangedEventArgs args) => ApplyFilters();
    private void OnSearchChanged(object sender, TextChangedEventArgs args) => ApplyFilters();
    private void OnDeviceClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is DashboardDevice device) DeviceInvoked?.Invoke(device.Id);
    }
    private void OnRefresh(object sender, RoutedEventArgs args) => RefreshRequested?.Invoke();
    private void OnDiagnostics(object sender, RoutedEventArgs args) => DiagnosticsRequested?.Invoke();
}

public sealed record DashboardDevice(string Id, string Name, string OriginalName, string Category, string Glyph,
    string Transport, bool Online, bool Low, int? Percent, double Gauge, string Level, string Status, string ReadTime,
    DateTimeOffset? ObservedAt, bool ConnectionUnknown)
{
    public Visibility AliasVisibility => Name == OriginalName ? Visibility.Collapsed : Visibility.Visible;

    internal static DashboardDevice From(Peripheral device, Preferences preferences, bool scanFailed = false)
    {
        string glyph = FlyoutWindow.DeviceGlyph(device);
        string category = glyph switch
        {
            "\uE765" => "keyboard", "\uE7F6" => "headset", "\uE967" => "controller",
            _ when IsMouse(device) => "mouse", _ => "other"
        };
        if (category == "other") glyph = "\uE772";
        bool online = !scanFailed && device.Connected && !device.IsCached;
        bool receiverUnconfirmed = !device.Connected && device.ReceiverPresent && !device.IsCached;
        bool low = !scanFailed && preferences.IsCurrentLow(device);
        string status = scanFailed ? device.GaugeValue.HasValue ? "扫描失败 · 上次读数" : "扫描失败 · 连接状态未知"
            : device.IsCached || !online && device.GaugeValue.HasValue
            ? device.IsCached ? "休眠或暂未响应 · 上次读数" : "离线 · 上次读数"
            : receiverUnconfirmed ? (device.Transport == "2.4G" ? "接收器已识别 · 暂未取得电量" : "接口已识别 · 暂未取得电量")
            : !online ? "离线" : device.Charging ? "充电中" : low ? "低电量"
            : device.GaugeValue.HasValue ? "在线" : device.Note ?? "在线 · 暂未取得电量";
        string readTime = device.BatteryUpdatedAt is { } time ? $"最近读数 {time.ToLocalTime():MM-dd HH:mm}" : "暂无读取时间";
        return new(device.Id, device.DisplayName, device.Name, category, glyph, device.Transport, online, low,
            device.DisplayBattery, device.GaugeValue ?? 0, device.Level, status, readTime, device.BatteryUpdatedAt, scanFailed || receiverUnconfirmed);
    }

    private static bool IsMouse(Peripheral device)
    {
        string description = device.Name + " " + device.Source;
        return new[] { "鼠标", "mouse", "viper", "deathadder", "basilisk", "naga", "cobra", "pro click",
            "mx master", "g pro", "ax5", "a7 ultra", "atk x1 ultra max 2.0" }.Any(value => description.Contains(value, StringComparison.OrdinalIgnoreCase));
    }

    internal static DashboardDevice[] FilterAndSort(IEnumerable<DashboardDevice> devices, string query, int filter, int sort)
    {
        var matches = devices.Where(device => (device.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || device.OriginalName.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            && (filter switch
            {
                1 => device.Online,
                2 => device.Online && device.Percent.HasValue,
                3 => device.Low,
                4 => !device.Online && !device.ConnectionUnknown,
                _ => true
            }));
        matches = sort switch
        {
            1 => matches,
            2 => matches.OrderBy(device => device.Percent ?? int.MaxValue),
            3 => matches.OrderByDescending(device => device.Percent ?? -1),
            4 => matches.OrderByDescending(device => device.ObservedAt),
            _ => matches.OrderBy(device => device.Category switch { "mouse" => 0, "keyboard" => 1, "headset" => 2, "controller" => 3, _ => 4 })
        };
        // Preserve the primary ordering while using the display name to break ties.
        return matches is IOrderedEnumerable<DashboardDevice> ordered
            ? ordered.ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
            : matches.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
