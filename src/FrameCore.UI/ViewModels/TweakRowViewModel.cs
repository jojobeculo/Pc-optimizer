using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameCore.Core.Engine;
using FrameCore.Core.Localization;
using FrameCore.Core.Models;

namespace FrameCore.UI.ViewModels;

/// <summary>One catalog optimization as shown in plans and in Pro mode (all fields the user asked for).</summary>
public sealed partial class TweakRowViewModel : ObservableObject
{
    public TweakDefinition Tweak { get; }
    [ObservableProperty] private TweakEvaluation _evaluation;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _hasActiveChange;
    public PlanSection Section { get; init; }

    private readonly Func<TweakRowViewModel, Task>? _apply;
    private readonly Func<TweakRowViewModel, Task>? _restore;

    public TweakRowViewModel(TweakDefinition tweak, TweakEvaluation evaluation, Func<TweakRowViewModel, Task>? apply = null, Func<TweakRowViewModel, Task>? restore = null)
    {
        Tweak = tweak;
        _evaluation = evaluation;
        _apply = apply;
        _restore = restore;
    }

    public string Id => Tweak.Id;
    public string Name => Tweak.Name.ToString();
    public string Group => Tweak.Group.ToString();
    public string Description => Tweak.Description.ToString();
    public string Impact => Tweak.Impact.ToString();
    public string Regressions => Tweak.Regressions.ToString();
    public Confidence Confidence => Tweak.Confidence;
    public RiskLevel Risk => Tweak.Risk;
    public TweakKind Kind => Tweak.Kind;
    public RestartRequirement Restart => Tweak.Restart;
    public bool NeedsRestart => Tweak.Restart != RestartRequirement.None;
    public bool Reversible => Tweak.Reversible;
    public string Sources => string.Join("\n", Tweak.Sources);
    public string Objective => Tweak.Objective?.ToString() ?? "";
    public string PersistenceText => Loc.T("persistence." + Tweak.Persistence);
    public string ImpactAreasText => Tweak.ImpactAreas.Count == 0 ? "" : string.Join(", ", Tweak.ImpactAreas.Select(a => Loc.T("impact." + a)))
        + (Tweak.CanAffectFrameRate ? "" : " — " + Loc.T("tweak.noFps"));
    public string ConflictsText => Tweak.Conflicts.Count == 0 ? Loc.T("common.none") : string.Join(", ", Tweak.Conflicts);
    /// <summary>How FrameCore checks and undoes this change, derived from its action types.</summary>
    public string VerificationText => string.Join("\n", Tweak.Actions.Select(a => a.Type).Distinct().Select(t => Loc.T("method.verify." + t)));
    public string RestorationText => Tweak.Reversible
        ? string.Join("\n", Tweak.Actions.Select(a => a.Type).Distinct().Select(t => Loc.T("method.restore." + t)))
        : Loc.T("method.restore.none");
    public bool HasSources => Tweak.Sources.Count > 0;
    public TweakStatus Status => Evaluation.Status;
    public bool Compatible => Evaluation.Compatible;
    public string Compatibility => Evaluation.Compatible ? Loc.T("tweak.compatible") : string.Join("\n", Evaluation.IncompatibilityReasons);
    public string CurrentValue => Evaluation.ActionStates.Count == 0 ? "" : string.Join("\n", Evaluation.ActionStates.Select((s, i) => Line(i, s.Readable ? s.Current : "? " + s.Error)));
    public string TargetValue => string.Join("\n", Evaluation.ActionStates.Select((s, i) => Line(i, s.Target)));

    /// <summary>"Name : value" so that several values of one optimisation can be told apart (registry value, service, task).</summary>
    private string Line(int index, string value)
    {
        if (index >= Tweak.Actions.Count) return value;
        var a = Tweak.Actions[index];
        var label = a.Type switch
        {
            "registry" or "dxSetting" => a.Name,
            "service" => a.Name,
            "task" => a.Path?.TrimEnd('\\').Split('\\').LastOrDefault(),
            _ => null,
        };
        return string.IsNullOrEmpty(label) || (Tweak.Actions.Count == 1 && a.Type != "registry") || value.StartsWith(label + "=", StringComparison.Ordinal)
            ? value : $"{label} : {value}";
    }
    public bool NeedsElevation => Evaluation.NeedsElevation;
    public bool IsExperimental => Tweak.Confidence == Confidence.Experimental;
    public bool IsNotRecommended => Tweak.Confidence == Confidence.NotRecommended;
    public string ProfilesText => Tweak.Profiles.Count == 0 ? Loc.T("tweak.proOnly") : string.Join(", ", Tweak.Profiles.Select(p => Loc.T("profile." + p)));
    public bool CanApply => Compatible && (Status != TweakStatus.Applied || !Tweak.Reversible);
    /// <summary>Maintenance operations have no lasting state: "applied" means there is nothing to do right now.</summary>
    public string StatusLabel => !Tweak.Reversible && Status == TweakStatus.Applied ? Loc.T("status.nothingToDo") : Loc.T("status." + Status);
    public bool CanRestore => HasActiveChange && Tweak.Reversible;

    partial void OnEvaluationChanged(TweakEvaluation value)
    {
        OnPropertyChanged(nameof(Status)); OnPropertyChanged(nameof(StatusLabel)); OnPropertyChanged(nameof(CurrentValue)); OnPropertyChanged(nameof(TargetValue));
        OnPropertyChanged(nameof(Compatible)); OnPropertyChanged(nameof(Compatibility)); OnPropertyChanged(nameof(CanApply)); OnPropertyChanged(nameof(NeedsElevation));
    }

    partial void OnHasActiveChangeChanged(bool value) => OnPropertyChanged(nameof(CanRestore));

    [RelayCommand] private Task Apply() => _apply?.Invoke(this) ?? Task.CompletedTask;
    [RelayCommand] private Task Restore() => _restore?.Invoke(this) ?? Task.CompletedTask;
}

public sealed class PropertyRow
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
    public PropertyRow() { }
    public PropertyRow(string label, string? value) { Label = label; Value = Clean(value); }

    /// <summary>What Windows sometimes reports for "nothing" ("None", "Unknown", "To Be Filled By O.E.M.") reads as unknown.</summary>
    private static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Loc.Unknown;
        var v = value.Trim();
        return v.Equals("None", StringComparison.OrdinalIgnoreCase) || v.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
            || v.Equals("Other", StringComparison.OrdinalIgnoreCase) || v.StartsWith("To Be Filled", StringComparison.OrdinalIgnoreCase)
            || v.Equals("Default string", StringComparison.OrdinalIgnoreCase) ? Loc.Unknown : v;
    }

    /// <summary>Vendor names as people write them (AMD, NVIDIA), not as the enum spells them.</summary>
    public static string Vendor(Enum vendor) => vendor.ToString() switch
    {
        "Amd" => "AMD", "Nvidia" => "NVIDIA", "Intel" => "Intel", "Microsoft" => "Microsoft", _ => Loc.Unknown,
    };
}
