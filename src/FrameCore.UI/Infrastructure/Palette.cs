using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace FrameCore.UI.Infrastructure;

/// <summary>
/// One colour per component, the same everywhere (home page curves, benchmark cards, history bars, overlay):
/// processor orange, graphics card blue, memory violet, storage teal, system amber.
/// </summary>
public static class Palette
{
    private static SolidColorBrush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!);
        b.Freeze();
        return b;
    }

    public static readonly SolidColorBrush Cpu = Frozen("#FF6B2C"), CpuSoft = Frozen("#33FF6B2C");
    public static readonly SolidColorBrush Gpu = Frozen("#2F7BF6"), GpuSoft = Frozen("#332F7BF6");
    public static readonly SolidColorBrush Memory = Frozen("#8B5CF6"), MemorySoft = Frozen("#338B5CF6");
    public static readonly SolidColorBrush Storage = Frozen("#12A89A"), StorageSoft = Frozen("#3312A89A");
    public static readonly SolidColorBrush Sys = Frozen("#F5A300"), SysSoft = Frozen("#40F5A300");
    public static readonly SolidColorBrush Network = Frozen("#0EA5E9"), NetworkSoft = Frozen("#330EA5E9");
    public static readonly SolidColorBrush Neutral = Frozen("#8A8178"), NeutralSoft = Frozen("#338A8178");

    /// <summary>Component key ("Cpu", "Gpu", "Memory", "Storage", "System", "Network") → (strong, soft) brushes.</summary>
    public static (SolidColorBrush strong, SolidColorBrush soft) For(string? component) => component switch
    {
        "Cpu" => (Cpu, CpuSoft), "Gpu" => (Gpu, GpuSoft), "Memory" => (Memory, MemorySoft), "Storage" => (Storage, StorageSoft),
        "System" => (Sys, SysSoft), "Network" => (Network, NetworkSoft), _ => (Neutral, NeutralSoft),
    };
}

/// <summary>
/// Temperature colour scale shared by the benchmark, the charts and the overlay:
/// blue (cool) → green → yellow → orange → red → purple (critical).
/// </summary>
public static class TempScale
{
    public static readonly (double t, Color c)[] Stops =
    {
        (30, (Color)ColorConverter.ConvertFromString("#2F7BF6")), (50, (Color)ColorConverter.ConvertFromString("#22C55E")),
        (68, (Color)ColorConverter.ConvertFromString("#FFB400")), (80, (Color)ColorConverter.ConvertFromString("#FF6B2C")),
        (90, (Color)ColorConverter.ConvertFromString("#EF4444")), (98, (Color)ColorConverter.ConvertFromString("#9333EA")),
    };

    private static readonly Dictionary<int, SolidColorBrush> Cache = new();

    public static Color ColorAt(double celsius)
    {
        if (double.IsNaN(celsius)) return (Color)ColorConverter.ConvertFromString("#8A8178");
        if (celsius <= Stops[0].t) return Stops[0].c;
        for (var i = 1; i < Stops.Length; i++)
        {
            if (celsius > Stops[i].t) continue;
            var (t0, c0) = Stops[i - 1]; var (t1, c1) = Stops[i];
            var f = (celsius - t0) / (t1 - t0);
            return Color.FromRgb((byte)(c0.R + (c1.R - c0.R) * f), (byte)(c0.G + (c1.G - c0.G) * f), (byte)(c0.B + (c1.B - c0.B) * f));
        }
        return Stops[^1].c;
    }

    public static SolidColorBrush BrushAt(double celsius)
    {
        var key = double.IsNaN(celsius) ? -1 : (int)Math.Round(celsius);
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var b)) return b;
            b = new SolidColorBrush(ColorAt(key < 0 ? double.NaN : key));
            b.Freeze();
            return Cache[key] = b;
        }
    }

    /// <summary>Vertical gradient for a chart whose Y axis goes from <paramref name="min"/> (bottom) to <paramref name="max"/> (top).</summary>
    public static LinearGradientBrush Vertical(double min, double max, double height, byte alpha = 255)
    {
        var g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, height), EndPoint = new(0, 0) };
        foreach (var (t, c) in Stops)
        {
            var offset = (t - min) / Math.Max(1e-6, max - min);
            g.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), Math.Clamp(offset, -0.5, 1.5)));
        }
        g.Freeze();
        return g;
    }

    /// <summary>"cool" | "normal" | "warm" | "hot" | "critical" — thresholds differ between processors and graphics cards.</summary>
    public static string Level(double celsius, bool gpu)
    {
        if (double.IsNaN(celsius)) return "unknown";
        var (cool, normal, warm, hot) = gpu ? (55.0, 76.0, 83.0, 88.0) : (60.0, 80.0, 90.0, 95.0);
        return celsius < cool ? "cool" : celsius < normal ? "normal" : celsius < warm ? "warm" : celsius < hot ? "hot" : "critical";
    }
}

/// <summary>°C (double, NaN = unknown) → brush of the temperature scale.</summary>
public sealed class TempToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) => value switch
    {
        double d => TempScale.BrushAt(d),
        float f => TempScale.BrushAt(f),
        _ => TempScale.BrushAt(double.NaN),
    };
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => Binding.DoNothing;
}
