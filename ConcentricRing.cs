namespace BatteryDisplay;

internal sealed record ConcentricRingLayer(int DeviceIndex, bool IsCenterDot, float Radius, float StrokeWidth, int? Battery, int LowThreshold, bool LowOverride = false, bool Charging = false)
{
    public bool Low => LowOverride || (!Charging && Battery is int value && value <= LowThreshold);
    public float ProgressAngle => 360f * Math.Clamp(Battery ?? 0, 0, 100) / 100f;
}

internal static class ConcentricRing
{
    public static List<ConcentricRingLayer> Layout(IReadOnlyList<Peripheral> devices, int lowThreshold = Preferences.DefaultLowBatteryThreshold,
        Func<Peripheral, int>? thresholdFor = null)
    {
        int Threshold(Peripheral device) => thresholdFor?.Invoke(device) ?? lowThreshold;
        ConcentricRingLayer Ring(int index, float radius, float stroke)
        {
            var device = devices[index];
            return new(index, false, radius, stroke, device.GaugeValue, Threshold(device), Charging: device.Connected && device.Charging);
        }
        int count = devices.Count;
        if (count == 0) return [];
        if (count == 1)
            return [Ring(0, 12.6f, 4.4f)];
        if (count == 2)
            return
            [
                Ring(0, 13.2f, 3.8f), Ring(1, 5.8f, 3.8f)
            ];
        if (count == 3)
            return
            [
                Ring(0, 13.8f, 2.9f), Ring(1, 8.8f, 2.9f), Ring(2, 3.8f, 2.9f)
            ];

        // 4+ devices: top 3 priority devices get outer/middle/inner rings; overflow devices share the center dot.
        var overflow = devices.Skip(3).ToArray();
        int? minOverflow = overflow.Select(d => d.GaugeValue).Where(v => v.HasValue).Min();
        bool anyOverflowLow = overflow.Any(d => !(d.Connected && d.Charging) && d.GaugeValue is int value && value <= Threshold(d));
        bool anyOverflowCharging = !anyOverflowLow && overflow.Any(d => d.Connected && d.Charging);
        return
        [
            Ring(0, 13.8f, 2.6f), Ring(1, 9.2f, 2.6f), Ring(2, 4.8f, 2.6f),
            new(3, true, 1.6f, 0f, minOverflow, thresholdFor is null ? lowThreshold : -1, anyOverflowLow, anyOverflowCharging)
        ];
    }
}
