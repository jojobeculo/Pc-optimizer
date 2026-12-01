using System.Net.Http;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameCore.BenchmarkManager;
using FrameCore.Core;
using FrameCore.Core.Elevation;
using FrameCore.Core.Localization;
using FrameCore.Core.Platform;
using FrameCore.HardwareDetection;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.Services;
using Microsoft.Win32;

namespace FrameCore.UI.ViewModels;

public sealed class UpdateManifest
{
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string? Notes { get; set; }
}

/// <summary>One value the overlay can show (check box in Settings).</summary>
public sealed partial class OverlayItemChoice : ObservableObject
{
    private readonly Action<OverlayItemChoice> _changed;
    public OverlayItemChoice(Action<OverlayItemChoice> changed) => _changed = changed;
    public string Key { get; init; } = "";
    public string Group { get; init; } = "";
    public string Label { get; init; } = "";
    public string Description { get; init; } = "";
    public System.Windows.Media.Brush Tint { get; init; } = Palette.Neutral;
    [ObservableProperty] private bool _isChecked;
    partial void OnIsCheckedChanged(bool value) => _changed(this);
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private AppSettings S => _shell.Services.Settings;

    [ObservableProperty] private string _language;
    [ObservableProperty] private string _theme;
    [ObservableProperty] private bool _createRestorePoint;
    [ObservableProperty] private bool _advancedSensors;
    [ObservableProperty] private bool _anonymizeReports;
    [ObservableProperty] private bool _checkForUpdates;
    [ObservableProperty] private string _updateUrl;
    [ObservableProperty] private string _presentMonPath;
    [ObservableProperty] private string _presentMonStatus = "";
    [ObservableProperty] private string _pawnIoStatus = "";
    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private string _reportStatus = "";
    // ---- 2.3: animations and overlay
    [ObservableProperty] private bool _reduceMotion;
    /// <summary>Background recorder started with Windows (Command centre history since switch-on).</summary>
    [ObservableProperty] private bool _recordSinceBoot;
    [ObservableProperty] private bool _overlayEnabled;
    [ObservableProperty] private string _overlayPosition;
    [ObservableProperty] private string _overlaySize;
    [ObservableProperty] private string _overlayOpacity;
    [ObservableProperty] private string _overlayLayout;
    [ObservableProperty] private bool _overlayHeatAlerts;
    [ObservableProperty] private bool _overlayShowLabels;
    public System.Collections.ObjectModel.ObservableCollection<OverlayItemChoice> OverlaySimpleItems { get; } = new();
    public System.Collections.ObjectModel.ObservableCollection<OverlayItemChoice> OverlayAdvancedItems { get; } = new();
    private bool _loadingOverlay;

    public string Version => AppInfo.Version;
    public string DataFolder => AppPaths.Root;

    public SettingsViewModel(ShellViewModel shell)
    {
        _shell = shell;
        _language = S.Language;
        _theme = S.Theme;
        _createRestorePoint = S.CreateRestorePoint;
        _advancedSensors = S.AdvancedSensors;
        _anonymizeReports = S.AnonymizeReports;
        _checkForUpdates = S.CheckForUpdates;
        _updateUrl = S.UpdateManifestUrl ?? "";
        _presentMonPath = S.PresentMonPath ?? "";
        PawnIoStatus = SensorService.PawnIoInstalled ? Loc.T("settings.pawnio.installed") : Loc.T("settings.pawnio.missing");
        _reduceMotion = S.ReduceMotion;
        _recordSinceBoot = S.RecordSinceBoot;
        _overlayEnabled = S.Overlay.Enabled;
        _overlayPosition = S.Overlay.Position;
        _overlaySize = S.Overlay.Scale switch { < 0.9 => "s", < 1.1 => "m", < 1.4 => "l", _ => "xl" };
        _overlayOpacity = S.Overlay.Opacity switch { < 0.5 => "40", < 0.7 => "60", < 0.9 => "80", _ => "100" };
        _overlayLayout = S.Overlay.Layout;
        _overlayHeatAlerts = S.Overlay.HeatAlerts;
        _overlayShowLabels = S.Overlay.ShowLabels;
        BuildOverlayItems();
        shell.Overlay.Toggled += (_, _) => { _overlayEnabled = S.Overlay.Enabled; OnPropertyChanged(nameof(OverlayEnabled)); };
        Loc.Instance.LanguageChanged += (_, _) => BuildOverlayItems();
    }

    private void BuildOverlayItems()
    {
        _loadingOverlay = true;
        OverlaySimpleItems.Clear(); OverlayAdvancedItems.Clear();
        foreach (var d in OverlayService.Catalog)
        {
            var item = new OverlayItemChoice(OnOverlayItemChanged)
            {
                Key = d.Key, Group = d.Group, Label = Loc.T("overlay.item." + d.Key), Description = Loc.T("overlay.item." + d.Key + ".desc"),
                Tint = Palette.For(d.Component).strong, IsChecked = S.Overlay.Items.Contains(d.Key),
            };
            (d.Group == "simple" ? OverlaySimpleItems : OverlayAdvancedItems).Add(item);
        }
        _loadingOverlay = false;
    }

    private void OnOverlayItemChanged(OverlayItemChoice item)
    {
        if (_loadingOverlay) return;
        // Keep the catalogue order so the overlay reads the same way every time.
        S.Overlay.Items = OverlayService.Catalog.Select(c => c.Key)
            .Where(k => OverlaySimpleItems.Concat(OverlayAdvancedItems).FirstOrDefault(i => i.Key == k)?.IsChecked == true).ToList();
        SaveOverlay();
        if (item.IsChecked && item.Key is "fps" or "fpsLow" or "frametime" && S.Overlay.Enabled) _ = EnsureWorkerForFpsAsync();
    }

    private void SaveOverlay()
    {
        S.Save();
        _shell.Overlay.Apply();
    }

    /// <summary>The frame counter reads the game's present events, which needs administrator rights (one UAC prompt).</summary>
    private async Task EnsureWorkerForFpsAsync()
    {
        if (_shell.Privileged.IsConnected) return;
        try { await Task.Run(() => _shell.Privileged.Ensure()); }
        catch (ElevationDeclinedException) { /* the overlay shows "admin" instead of the FPS */ }
        catch (Exception ex) { Log.Warn("Settings", "overlay elevation: " + ex.Message); }
    }

    partial void OnReduceMotionChanged(bool value) { S.ReduceMotion = value; S.Save(); Motion.UserReduced = value; }
    partial void OnRecordSinceBootChanged(bool value) { S.RecordSinceBoot = value; S.Save(); HistoryRecorder.SetEnabled(_shell.Services.Registry, value); }
    partial void OnOverlayEnabledChanged(bool value)
    {
        S.Overlay.Enabled = value;
        SaveOverlay();
        if (value && S.Overlay.Items.Any(k => k is "fps" or "fpsLow" or "frametime")) _ = EnsureWorkerForFpsAsync();
    }
    partial void OnOverlayPositionChanged(string value) { S.Overlay.Position = value; SaveOverlay(); }
    partial void OnOverlaySizeChanged(string value) { S.Overlay.Scale = value switch { "s" => 0.85, "l" => 1.25, "xl" => 1.5, _ => 1.0 }; SaveOverlay(); }
    partial void OnOverlayOpacityChanged(string value) { S.Overlay.Opacity = value switch { "40" => 0.4, "60" => 0.6, "100" => 1.0, _ => 0.8 }; SaveOverlay(); }
    partial void OnOverlayLayoutChanged(string value) { S.Overlay.Layout = value; SaveOverlay(); }
    partial void OnOverlayHeatAlertsChanged(bool value) { S.Overlay.HeatAlerts = value; SaveOverlay(); }
    partial void OnOverlayShowLabelsChanged(bool value) { S.Overlay.ShowLabels = value; SaveOverlay(); }

    partial void OnLanguageChanged(string value)
    {
        S.Language = value; S.Save();
        Loc.Instance.SetLanguage(value);
        _shell.RefreshLanguage();
        PawnIoStatus = SensorService.PawnIoInstalled ? Loc.T("settings.pawnio.installed") : Loc.T("settings.pawnio.missing");
        _ = _shell.RunDiagnostic(); // findings are generated in the active language
    }

    partial void OnThemeChanged(string value) { S.Theme = value; S.Save(); App.ApplyTheme(value); }
    partial void OnCreateRestorePointChanged(bool value) { S.CreateRestorePoint = value; S.Save(); _shell.Optimization.CreateRestorePoint = value; }
    partial void OnAnonymizeReportsChanged(bool value) { S.AnonymizeReports = value; S.Save(); }
    partial void OnCheckForUpdatesChanged(bool value) { S.CheckForUpdates = value; S.Save(); }
    partial void OnUpdateUrlChanged(string value) { S.UpdateManifestUrl = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); S.Save(); }

    partial void OnAdvancedSensorsChanged(bool value)
    {
        S.AdvancedSensors = value; S.Save();
        if (!value) return;
        if (!SensorService.PawnIoInstalled) Dialogs.Info(Loc.T("settings.sensors.title"), Loc.T("settings.sensors.noPawnIo"));
        _ = ConnectSensorsAsync();
    }

    /// <summary>Starts the elevated worker off the UI thread (the UAC prompt and the connection can take seconds).</summary>
    private async Task ConnectSensorsAsync()
    {
        try { await Task.Run(() => _shell.Privileged.Ensure()); }
        catch (ElevationDeclinedException) { AdvancedSensors = false; }
        catch (Exception ex) { Log.Error("Settings", "Sensors elevation failed", ex); Dialogs.Error(ex.Message); AdvancedSensors = false; }
    }

    [RelayCommand]
    private void BrowsePresentMon()
    {
        var dlg = new OpenFileDialog { Filter = "PresentMon|PresentMon*.exe|*.exe|*.exe" };
        if (dlg.ShowDialog() != true) return;
        PresentMonPath = dlg.FileName;
        ValidatePresentMon();
    }

    [RelayCommand]
    private void ValidatePresentMon()
    {
        var (ok, reason) = PresentMonRunner.Validate(PresentMonPath);
        PresentMonStatus = ok ? Loc.T("settings.pm.valid") : reason ?? "";
        S.PresentMonPath = ok ? PresentMonPath : null;
        S.Save();
    }

    [RelayCommand] private void OpenPawnIo() => Dialogs.OpenUri("https://pawnio.eu/");
    [RelayCommand] private void OpenPresentMon() => Dialogs.OpenUri("https://game.intel.com/us/intel-presentmon/");
    [RelayCommand] private void OpenLogs() => Dialogs.OpenUri(AppPaths.Logs);
    [RelayCommand] private void OpenData() => Dialogs.OpenUri(AppPaths.Root);
    [RelayCommand] private void OpenDocs() => Dialogs.OpenUri(Path.Combine(AppPaths.InstallDir, "docs"));

    /// <summary>Illustrated PDF report (scores, benchmark, problems, storage, security, upgrades).</summary>
    [RelayCommand]
    private async Task ExportPdfReport()
    {
        await _shell.HealthPage.ExportPdfCommand.ExecuteAsync(null);
        ReportStatus = _shell.HealthPage.Status;
    }

    [RelayCommand]
    private void ExportReport(string format)
    {
        var r = _shell.Diagnostic;
        if (r == null) { ReportStatus = Loc.T("settings.report.needDiag"); return; }
        var html = format == "html";
        var dlg = new SaveFileDialog
        {
            FileName = $"FrameCore-rapport-{DateTime.Now:yyyyMMdd-HHmm}.{(html ? "html" : "json")}",
            Filter = html ? "HTML|*.html" : "JSON|*.json",
            InitialDirectory = AppPaths.Reports,
        };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, html ? ReportService.BuildHtml(r, _shell.Services.Journal, AnonymizeReports) : ReportService.BuildJson(r, _shell.Services.Journal, AnonymizeReports));
        ReportStatus = Loc.T("settings.report.saved", dlg.FileName);
        if (html) Dialogs.OpenUri(dlg.FileName);
    }

    /// <summary>
    /// Optional update check against a user-configured manifest {version, url, sha256}. The installer is only started
    /// if its SHA-256 matches and its Authenticode signature is valid. Disabled by default; no server is contacted otherwise.
    /// </summary>
    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (string.IsNullOrWhiteSpace(UpdateUrl) || !UpdateUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { UpdateStatus = Loc.T("update.needHttps"); return; }
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("FrameCore-Updater/" + AppInfo.Version);
            var m = JsonSerializer.Deserialize<UpdateManifest>(await http.GetStringAsync(UpdateUrl), Json.Options);
            if (m == null || !System.Version.TryParse(m.Version, out var remote) || string.IsNullOrWhiteSpace(m.Sha256)
                || !Uri.TryCreate(m.Url, UriKind.Absolute, out var setupUri) || setupUri.Scheme != Uri.UriSchemeHttps)
            { UpdateStatus = Loc.T("update.badManifest"); return; }
            if (remote <= System.Version.Parse(AppInfo.Version)) { UpdateStatus = Loc.T("update.upToDate"); return; }
            if (!Dialogs.Confirm(Loc.T("update.title"), Loc.T("update.available", m.Version, m.Notes ?? ""), Loc.T("update.download"))) return;
            var file = Path.Combine(Path.GetTempPath(), $"FrameCore-Setup-{m.Version}.exe");
            await File.WriteAllBytesAsync(file, await http.GetByteArrayAsync(setupUri));
            var hash = Authenticode.Sha256(file);
            var sig = Authenticode.Verify(file);
            if (!hash.Equals(m.Sha256, StringComparison.OrdinalIgnoreCase)) { File.Delete(file); UpdateStatus = Loc.T("update.hashMismatch"); return; }
            if (!sig.Valid && !Dialogs.Confirm(Loc.T("update.title"), Loc.T("update.unsignedConfirm"), Loc.T("update.runAnyway"), true))
            { File.Delete(file); UpdateStatus = Loc.T("update.unsigned", sig.Error); return; }
            UpdateStatus = sig.Valid ? Loc.T("update.verified", sig.Subject) : Loc.T("update.hashOnly");
            if (Dialogs.Confirm(Loc.T("update.title"), Loc.T("update.run"))) Dialogs.OpenUri(file);
        }
        catch (Exception ex) { UpdateStatus = ex.Message; }
    }
}
