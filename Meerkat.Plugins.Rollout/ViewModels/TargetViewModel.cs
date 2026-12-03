using CommunityToolkit.Mvvm.ComponentModel;

namespace Meerkat.Plugins.Rollout.ViewModels;

/// <summary>One target on the tab.</summary>
public sealed partial class TargetViewModel(string id) : ObservableObject
{
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string? _machineText;

    [ObservableProperty]
    private bool _isReady;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _canPreview;

    [ObservableProperty]
    private bool _hasPreview;

    [ObservableProperty]
    private string _previewTitle = string.Empty;

    [ObservableProperty]
    private string? _previewText;

    [ObservableProperty]
    private bool _isPreviewing;

    [ObservableProperty]
    private string? _previewProblem;

    [ObservableProperty]
    private bool _canRollOut;

    [ObservableProperty]
    private bool _showRollOut;

    [ObservableProperty]
    private bool _isAsking;

    [ObservableProperty]
    private string _question = string.Empty;

    [ObservableProperty]
    private string _questionDetail = string.Empty;

    [ObservableProperty]
    private string _commandText = string.Empty;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    private string? _runText;

    [ObservableProperty]
    private bool _isRunSuccess;

    [ObservableProperty]
    private bool _isRunProblem;

    [ObservableProperty]
    private bool _canDismiss;

    [ObservableProperty]
    private string? _output;

    [ObservableProperty]
    private bool _isRunning;

    public string Id { get; } = id;

    /// <summary>The preview the open question is about.</summary>
    internal Preview? Asked { get; set; }
}
