using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameCore.Core.Localization;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.Services;

namespace FrameCore.UI.ViewModels;

/// <summary>A tile of the dashboard's "Quick access" grid.</summary>
public sealed record Shortcut(string Title, string Detail, string Icon, string Color, string Target)
{
    public System.Windows.Media.Geometry? Glyph => System.Windows.Application.Current?.TryFindResource("Icon." + Icon) as System.Windows.Media.Geometry;
}

/// <summary>Home as a dashboard (2.4): games, live instruments, quick access and the "Potential gain" panel.</summary>
public sealed partial class HomeViewModel
{
    // ------------------------------------------------------------------ live instruments (fractions for the rings)
    [ObservableProperty] private double _cpuLoad = double.NaN;
    [ObservableProperty] private double _gpuLoad = double.NaN;
    [ObservableProperty] private double _ramLoad = double.NaN;
    [ObservableProperty] private double _cpuTempValue = double.NaN;
    [ObservableProperty] private double _gpuTempValue = double.NaN;
    [ObservableProperty] private string _cpuLoadText = "—";
    [ObservableProperty] private string _gpuLoadText = "—";
    [ObservableProperty] private string _ramLoadText = "—";
    [ObservableProperty] private string _tempsText = "";

    public GameCenterService Games => _shell.GameCenter;
    public NowPlayingState Playing => _shell.NowPlaying;

    public ObservableCollection<Shortcut> Shortcuts { get; } = new();

    private void BuildShortcuts()
    {
        Shortcuts.Clear();
        foreach (var s in new[]
        {
            new Shortcut(Loc.T("home.sc.optimize"), Loc.T("home.sc.optimize.d"), "Optimize", "#22B35E", "optimization"),
            new Shortcut(Loc.T("home.sc.bench"), Loc.T("home.sc.bench.d"), "Bench", "#FF3D7F", "benchmark"),
            new Shortcut(Loc.T("home.sc.detective"), Loc.T("home.sc.detective.d"), "Search", "#8B5CF6", "detective"),
            new Shortcut(Loc.T("home.sc.command"), Loc.T("home.sc.command.d"), "Activity", "#12A89A", "hardware"),
            new Shortcut(Loc.T("home.sc.games"), Loc.T("home.sc.games.d"), "Games", "#2F7BF6", "games"),
            new Shortcut(Loc.T("home.sc.drivers"), Loc.T("home.sc.drivers.d"), "Drivers", "#5B5FEF", "drivers"),
            new Shortcut(Loc.T("home.sc.health"), Loc.T("home.sc.health.d"), "Shield", "#10B981", "health"),
            new Shortcut(Loc.T("home.sc.restore"), Loc.T("home.sc.restore.d"), "Restore", "#0EA5E9", "restore"),
        }) Shortcuts.Add(s);
    }

    [RelayCommand] private void Go(string? target) { if (!string.IsNullOrEmpty(target)) _shell.Navigate(target); }

    [RelayCommand] private void PlayGame(GameCard? card) => _shell.GameCenter.Launch(card);

    private void OnDashboardSample(MonitorSnapshot s)
    {
        CpuLoad = (s.Cpu.TotalPercent ?? double.NaN) / 100;
        CpuLoadText = s.Cpu.TotalPercent is { } c ? c.ToString("0", CultureInfo.CurrentCulture) : "—";
        var g = s.PrimaryGpu;
        GpuLoad = (g?.UtilizationPercent ?? double.NaN) / 100;
        GpuLoadText = g?.UtilizationPercent is { } gu ? gu.ToString("0", CultureInfo.CurrentCulture) : "—";
        RamLoad = s.Memory.TotalBytes > 0 ? s.Memory.UsedPercent / 100 : double.NaN;
        RamLoadText = s.Memory.TotalBytes > 0 ? s.Memory.UsedPercent.ToString("0", CultureInfo.CurrentCulture) : "—";
        CpuTempValue = s.CpuTemp ?? double.NaN;
        GpuTempValue = (g?.TemperatureC ?? s.GpuTemp) ?? double.NaN;
        TempsText = double.IsNaN(CpuTempValue) && double.IsNaN(GpuTempValue) ? Loc.T("home.temps.none")
            : Loc.T("home.temps.value", double.IsNaN(CpuTempValue) ? "—" : CpuTempValue.ToString("0", CultureInfo.CurrentCulture),
                                        double.IsNaN(GpuTempValue) ? "—" : GpuTempValue.ToString("0", CultureInfo.CurrentCulture));
    }

    // ------------------------------------------------------------------ "Potential gain": ranked upgrades with today's prices
    [ObservableProperty] private bool _showGains;
    [ObservableProperty] private bool _gainsLoading;
    [ObservableProperty] private UpgradeAdvice? _selectedGain;
    [ObservableProperty] private string _pricesNote = "";
    public ObservableCollection<UpgradeAdvice> Gains => _shell.HealthPage.Upgrades;
    [ObservableProperty] private int _gainsCount;

    [RelayCommand]
    private async Task OpenGains()
    {
        ShowGains = true;
        var prices = UpgradePrices.Load();
        // "1er décembre" in French, as it is written.
        var day = prices.CheckedOn.Day == 1 && Loc.Language != "en" ? "1er" : prices.CheckedOn.Day.ToString(CultureInfo.CurrentCulture);
        PricesNote = (prices.CheckedOn > DateTime.MinValue ? Loc.T("upgrade.panel.pricesOn", day + prices.CheckedOn.ToString(" MMMM yyyy", CultureInfo.CurrentCulture)) + " " : "") + prices.Note;
        if (Gains.Count == 0)
        {
            GainsLoading = true;
            try
            {
                await _shell.HealthPage.RefreshAsync();
                // A refresh started elsewhere (after the diagnostic) may still be running: wait for it.
                for (var i = 0; i < 300 && _shell.HealthPage.Loading; i++) await Task.Delay(100);
            }
            finally { GainsLoading = false; }
        }
        GainsCount = Gains.Count;
        NoGains = Gains.Count == 0;
        SelectGain(Gains.FirstOrDefault());
    }

    [ObservableProperty] private bool _noGains;

    [RelayCommand] private void CloseGains() => ShowGains = false;
    [RelayCommand]
    private void SelectGain(UpgradeAdvice? a)
    {
        if (a == null) return;
        foreach (var g in Gains) g.IsSelected = ReferenceEquals(g, a);
        SelectedGain = a;
    }
    [RelayCommand] private void OpenLink(string? url) { if (!string.IsNullOrEmpty(url)) Dialogs.OpenUri(url); }
}
