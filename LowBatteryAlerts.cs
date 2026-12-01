namespace BatteryDisplay;

internal sealed class LowBatteryAlerts
{
    private readonly Dictionary<string, int> notified = new(StringComparer.Ordinal);

    public void Observe(IEnumerable<Peripheral> devices, bool enabled, Func<Peripheral, bool> notify,
        int threshold = Preferences.DefaultLowBatteryThreshold, Func<Peripheral, int>? deviceThreshold = null)
    {
        foreach (var device in devices)
        {
            if (!device.Connected || device.IsCached || device.GaugeValue is not int level) continue;
            int limit = deviceThreshold?.Invoke(device) ?? threshold;
            if (level >= limit + 5 || notified.TryGetValue(device.Id, out int previousLimit) && previousLimit != limit)
                notified.Remove(device.Id);
            if (enabled && !device.Charging && level <= limit && !notified.ContainsKey(device.Id) && notify(device))
                notified[device.Id] = limit;
        }
    }
}
