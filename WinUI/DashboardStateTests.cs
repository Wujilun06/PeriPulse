namespace BatteryDisplay;

internal static class DashboardStateTests
{
    internal static int Run(List<string> failures)
    {
        int checks = 0;
        void Check(bool result, string label) { checks++; if (!result) failures.Add(label); }
        var preferences = Preferences.FromJson("""
            {"HiddenDevices":["old-hidden"],"DeviceAliases":{"mouse":"MCHOSE 自用"},"DeviceOrder":["mouse"],
             "LowBatteryThreshold":20,"DeviceAlertThresholds":{"mouse":30,"invalid":51}}
            """);
        Check(!preferences.DeviceAlertsEnabled("old-hidden") && preferences.DashboardHiddenDevices.Count == 0,
            "Legacy hidden tray devices retain their reminder policy and remain visible in the dashboard");
        preferences.SetDeviceAlertsEnabled("old-hidden", true);
        Check(preferences.DeviceAlertsEnabled("old-hidden") && preferences.HiddenDevices.Contains("old-hidden"),
            "A tray-hidden device can independently enable notifications");
        Check(preferences.LowBatteryThresholdFor("mouse") == 30 && preferences.LowBatteryThresholdFor("invalid") == 20
            && preferences.DeviceOrder.SequenceEqual(new[] { "mouse" }), "Settings preserve order and validate per-device thresholds");
        var mouse = new Peripheral("mouse", "MCHOSE AX5 V2", true, 28, "HID", "2.4G", BatteryUpdatedAt: DateTimeOffset.Now);
        var item = DashboardDevice.From(preferences.Present([mouse])[0], preferences);
        Check(item is { Category: "mouse", Low: true, Online: true, Percent: 28 }, "Device override drives low battery state");
        Check(DashboardDevice.FilterAndSort([item], "自用", 3, 1).SingleOrDefault() == item,
            "Low filter and alias search use the displayed device");
        var states = new[]
        {
            DashboardDevice.From(mouse with { Charging = true }, preferences),
            DashboardDevice.From(mouse with { IsCached = true, Connected = false }, preferences),
            DashboardDevice.From(mouse with { Connected = false }, preferences),
            DashboardDevice.From(new Peripheral("headset", "Buds 耳机", true, null, ""), preferences)
        };
        Check(states[0] is { Low: false, Status: "充电中" }, "Charging readings suppress low status");
        Check(states[1] is { Online: false, Low: false } && states[1].Status.Contains("上次读数"),
            "Cached sleep readings are visibly stale");
        Check(states[2] is { Online: false, Low: false } && states[2].Status.Contains("离线"),
            "Offline readings are visibly stale");
        Check(states[3] is { Category: "headset", Online: true, Percent: null, Level: "—" }
            && DashboardDevice.FilterAndSort(states, "", 2, 0).Length == 1, "No reading remains distinct from 0% and current battery");
        Check(DashboardDevice.From(mouse, preferences, scanFailed: true) is { Online: false, Low: false, Status: "扫描失败 · 上次读数" },
            "A failed refresh does not show the preceding reading as current");
        Check(DashboardDevice.From(new("tk", "BWV4 TKL", true, 61, "Windows 上报"), preferences).Category == "keyboard"
            && DashboardDevice.From(new("fu", "Furina Endless Solo of Solitude", true, 10, "Windows 上报"), preferences).Category == "headset"
            && DashboardDevice.From(new("rd", "REDMI Buds 8 活力版", false, 70, "Windows 上报"), preferences).Category == "headset"
            && DashboardDevice.From(new("g87", "MCHOSE G87 5.0", false, 97, "Windows 上报"), preferences).Category == "keyboard",
            "Reported Bluetooth model names are shown in their actual categories");
        var atkBluetooth = new Peripheral("atk-bt", "ATK X1 ULTRA MAX 2.0", false, 80, "Windows 上报");
        var atkReceiver = new Peripheral("atk-rf", "ATK 8K NANO 鼠标接收器", true, 79, "CompX 电量服务", "2.4G");
        var atkSettings = Preferences.FromJson("""{"DeviceLinks":{"atk-rf":"atk-bt"}}""");
        Check(DashboardDevice.From(atkSettings.Present([atkBluetooth, atkReceiver]).Single(), atkSettings)
            is { Category: "mouse", Transport: "2.4G", Online: true, Percent: 79 }
            && DashboardDevice.From(atkSettings.Present([
                atkBluetooth with { Connected = true, Battery = 78 },
                atkReceiver with { Connected = false, Battery = null, ReceiverPresent = true }
            ]).Single(), atkSettings) is { Category: "mouse", Transport: "蓝牙", Online: true, Percent: 78 },
            "Linked ATK modes show the battery and transport from the active connection");
        var unconfirmed = DashboardDevice.From(mouse with { Connected = false, Battery = null, ReceiverPresent = true }, preferences);
        Check(unconfirmed is { Online: false, Percent: null, Status: "接收器已识别 · 暂未取得电量" }
            && DashboardDevice.FilterAndSort([unconfirmed], "", 4, 0).Length == 0,
            "An enumerated receiver with no reading does not assert that its device is offline");
        return checks;
    }
}
