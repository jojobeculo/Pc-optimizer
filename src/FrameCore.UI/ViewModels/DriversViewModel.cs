using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameCore.Core.Elevation;
using FrameCore.Core.Localization;
using FrameCore.Core.Models;
using FrameCore.DriverManager;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.Services;

namespace FrameCore.UI.ViewModels;

public sealed partial class DriverUpdateRow : ObservableObject
{
    public DriverUpdate Update { get; init; } = null!;
    [ObservableProperty] private bool _isSelected;
    public string Title => Update.Title;
    public string Detail => $"{Update.DriverManufacturer} · {Update.DriverClass} · {Update.DriverDate:d}";
}

public sealed partial class DriversViewModel : ObservableObject, IDiagnosticConsumer
{
    private readonly ShellViewModel _shell;
    private List<DriverEntry> _all = new();

    [ObservableProperty] private string _category = "All";
    [ObservableProperty] private bool _searching;
    [ObservableProperty] private string _wuStatus = "";
    [ObservableProperty] private DriverEntry? _selected;

    public ObservableCollection<DriverEntry> Drivers { get; } = new();
    public ObservableCollection<DriverUpdateRow> Updates { get; } = new();
    public ObservableCollection<Finding> Findings { get; } = new();
    public ObservableCollection<LinkInfo> OfficialSources { get; } = new();
    /// <summary>Driver versions seen changing between diagnostics on this PC.</summary>
    public ObservableCollection<string> History { get; } = new();
    /// <summary>Drivers FrameCore cannot install: where to get them and how (graphics card, AMD chipset, maker audio / network).</summary>
    public ObservableCollection<ManualDriver> ManualDrivers { get; } = new();

    /// <summary>True once Windows Update has been asked (the "installable" list then means something, even empty).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] private bool _searched;
    public int ManualToDo => ManualDrivers.Count(m => m.NeedsAction);
    public int SelectedCount => Updates.Count(u => u.IsSelected);
    public bool CanInstall => SelectedCount > 0;

    public void SetManual(IEnumerable<ManualDriver> list)
    {
        ManualDrivers.Clear();
        foreach (var m in list) ManualDrivers.Add(m);
        OnPropertyChanged(nameof(ManualToDo)); OnPropertyChanged(nameof(Summary)); OnPropertyChanged(nameof(AllGood));
    }
    public string Summary => !Searched ? (ManualToDo == 0 ? Loc.T("drivers.summary.notYetNone") : Loc.T("drivers.summary.notYet", ManualToDo))
        : Updates.Count == 0 && ManualToDo == 0 ? Loc.T("drivers.summary.allGood")
        : Loc.T("drivers.summary.found", Updates.Count, ManualToDo);
    public bool AllGood => Searched && Updates.Count == 0 && ManualToDo == 0;

    public DriversViewModel(ShellViewModel shell) => _shell = shell;

    public void OnDiagnostic(DiagnosticResult r)
    {
        History.Clear();
        try
        {
            foreach (var c in DriverHistory.Record(r.Drivers).Take(30))
                History.Add(Loc.T("drivers.history.line", c.DetectedUtc.ToLocalTime().ToString("g"), c.Device, c.OldVersion ?? "?", c.NewVersion ?? "?"));
        }
        catch (Exception ex) { Core.Log.Warn("Drivers", ex.Message); }
        _all = r.Drivers;
        Filter();
        Findings.Clear();
        foreach (var f in r.Findings.Where(f => f.Category == "Drivers")) Findings.Add(f);
        SetManual(DriverGuide.Build(_all, r.Profile));
        OfficialSources.Clear();
        foreach (var s in _all.Where(d => d.OfficialUrl != null && d.Category is "Gpu" or "Chipset" or "Audio" or "Ethernet" or "WiFi")
                     .Select(d => new LinkInfo($"{Loc.T("drivers.cat." + d.Category)} — {d.OfficialSource}", d.OfficialUrl!)).DistinctBy(l => l.Label))
            OfficialSources.Add(s);
    }

    partial void OnCategoryChanged(string value) => Filter();

    private void Filter()
    {
        Drivers.Clear();
        foreach (var d in _all.Where(d => Category == "All" ? d.Category != "Other" : d.Category == Category)) Drivers.Add(d);
    }

    [RelayCommand]
    private async Task SearchWindowsUpdate()
    {
        Searching = true;
        WuStatus = Loc.T("drivers.wu.searching");
        Updates.Clear();
        try
        {
            var list = await Task.Run(WindowsUpdateDrivers.Search);
            foreach (var u in list)
            {
                // Everything Windows Update offers is ticked: it only offers a driver ranked better than the one in place.
                var row = new DriverUpdateRow { Update = u, IsSelected = true };
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DriverUpdateRow.IsSelected)) { OnPropertyChanged(nameof(SelectedCount)); OnPropertyChanged(nameof(CanInstall)); } };
                Updates.Add(row);
            }
            WuStatus = list.Count == 0 ? Loc.T("drivers.wu.none") : "";
            Searched = true;
        }
        catch (Exception ex) { WuStatus = Loc.T("drivers.wu.error", ex.Message); }
        finally
        {
            Searching = false;
            OnPropertyChanged(nameof(SelectedCount)); OnPropertyChanged(nameof(CanInstall)); OnPropertyChanged(nameof(Summary)); OnPropertyChanged(nameof(AllGood));
        }
    }

    [RelayCommand]
    private async Task InstallSelected()
    {
        var selected = Updates.Where(u => u.IsSelected).ToList();
        if (selected.Count == 0) return;
        if (!Dialogs.Confirm(Loc.T("drivers.install.title"), Loc.T("drivers.install.confirm"), Loc.T("drivers.install.ok"), false, selected.Select(s => s.Title))) return;
        _shell.IsBusy = true;
        _shell.BusyText = Loc.T("drivers.install.progress");
        try
        {
            var r = await Task.Run(() => _shell.Privileged.InstallDriverUpdates(selected.Select(s => s.Update.UpdateId).ToList()));
            Dialogs.Info(Loc.T("drivers.install.title"), r.Success ? Loc.T("drivers.install.done") + (r.RebootRequired ? "\n" + Loc.T("apply.reboot") : "") : Loc.T("drivers.install.failed"), r.Messages);
        }
        catch (ElevationDeclinedException) { Dialogs.Info(Loc.T("drivers.install.title"), Loc.T("elevation.declined")); }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
        finally { _shell.IsBusy = false; _shell.BusyText = ""; }
    }

    [RelayCommand] private void OpenUri(string uri) => Dialogs.OpenUri(uri);
    [RelayCommand] private void OpenDeviceManager() => Dialogs.OpenUri("devmgmt.msc");
    [RelayCommand] private void OpenRollbackHelp() => Dialogs.Info(Loc.T("drivers.rollback.title"), Loc.T("drivers.rollback.detail"));
}
