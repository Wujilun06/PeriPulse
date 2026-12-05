namespace BatteryDisplay;

internal sealed class BluetoothFullBatteryCheck
{
    internal static readonly TimeSpan ConfirmationDelay = TimeSpan.FromSeconds(12);
    private Dictionary<string, DateTimeOffset> fullSince = new(StringComparer.Ordinal);

    public List<Peripheral> Apply(IReadOnlyList<Peripheral> devices, DateTimeOffset now, out bool needsConfirmation)
    {
        var current = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var result = new List<Peripheral>(devices.Count);
        needsConfirmation = false;
        foreach (var device in devices)
        {
            if (device is not { Transport: "蓝牙", Connected: true, Battery: 100, IsCached: false })
            {
                result.Add(device);
                continue;
            }

            var first = fullSince.GetValueOrDefault(device.Id, now);
            if (now < first || device.Charging) first = device.Charging ? now - ConfirmationDelay : now;
            current.Add(device.Id, first);
            if (now - first >= ConfirmationDelay)
            {
                result.Add(device);
                continue;
            }

            needsConfirmation = true;
            DebugService.Log("标准蓝牙", "full-battery-awaiting-confirmation",
                new { Device = DebugService.Key(device.Id), device.Source });
            result.Add(device with { Battery = null, Gauge = null, VendorDisplay = null,
                LevelDescription = null, Note = "已连接 · 正在复核电量" });
        }
        fullSince = current;
        return result;
    }

    public void Reset() => fullSince.Clear();
}
