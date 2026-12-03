using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Rollout.ViewModels;

public sealed partial class RolloutViewModel(
    RolloutController controller,
    MachineRegistry machines,
    IOverlayCommands commands,
    TimeProvider timeProvider) : ObservableObject
{
    // Follows running programs, and notices a preview getting too old. Stopped when neither can happen.
    private DispatcherTimer? _timer;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _summary = string.Empty;

    public ObservableCollection<TargetViewModel> Targets { get; } = [];

    /// <summary>Brings the tab up to date, keeping the entries that are there, with what is open on them.</summary>
    public void Update()
    {
        var targets = controller.Targets;
        foreach (var gone in Targets.Where(shown => targets.All(target => target.Id != shown.Id)).ToList())
        {
            Targets.Remove(gone);
        }

        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];
            var shown = Targets.FirstOrDefault(item => item.Id == target.Id);
            if (shown is null)
            {
                Targets.Insert(index, shown = new TargetViewModel(target.Id));
            }
            else if (Targets.IndexOf(shown) != index)
            {
                Targets.Move(Targets.IndexOf(shown), index);
            }

            Show(shown, target);
        }

        IsEmpty = targets.Count == 0;
        Summary = targets.Count == 0 ? "nothing set up" : targets.Count == 1 ? "1 target" : $"{targets.Count} targets";
        Schedule();
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    private void Schedule()
    {
        TimeSpan? every = controller.IsAnyBusy ? TimeSpan.FromMilliseconds(500)
            : controller.Targets.Any(controller.CanRollOut) ? TimeSpan.FromSeconds(5)
            : null;
        if (every is null)
        {
            Stop();
        }
        else if (_timer?.Interval != every)
        {
            Stop();
            _timer = new DispatcherTimer { Interval = every.Value };
            _timer.Tick += (_, _) => Update();
            _timer.Start();
        }
    }

    private string Clock(DateTimeOffset time) => $"{TimeZoneInfo.ConvertTime(time, timeProvider.LocalTimeZone):HH:mm}";

    private void Show(TargetViewModel shown, RolloutTarget target)
    {
        var activity = controller.ActivityOf(target.Id);
        var preview = controller.PreviewOf(target.Id);
        var run = controller.RunOf(target.Id);
        shown.Name = target.Name;
        shown.MachineText = target.MachineId is { } machineId && machines.Find(machineId) is { } machine ? $"on {machine.DisplayName}" : null;
        shown.IsReady = target.IsReady;
        shown.IsBusy = activity != Activity.None;
        shown.CanPreview = target.IsReady && activity == Activity.None;

        shown.IsPreviewing = activity is Activity.Previewing or Activity.LookingAgain;
        shown.HasPreview = shown.IsPreviewing || preview is not null;
        shown.PreviewText = shown.IsPreviewing
            ? controller.PreviewLogOf(target.Id) is { Version: > 0 } live ? live.Text : null
            : preview is { Text.Length: > 0 } ? preview.Text : null;
        shown.PreviewProblem = shown.IsPreviewing ? null : preview?.Problem;
        shown.CanRollOut = controller.CanRollOut(target);
        shown.ShowRollOut = !shown.IsPreviewing && preview is { Problem: null };
        shown.PreviewTitle = activity switch
        {
            Activity.Previewing => "Running the preview …",
            Activity.LookingAgain => "Looking once more before rolling out …",
            _ when preview is null => string.Empty,
            _ when preview.Problem is not null => $"Preview of {Clock(preview.At)} · does not allow to roll out",
            _ when !shown.CanRollOut => $"Preview of {Clock(preview.At)} · too old, look again",
            _ => $"Preview of {Clock(preview.At)} · {Lines(preview.Text)} · valid until {Clock(controller.ValidUntil(target, preview))}",
        };

        // A question only stands for the preview it was asked below, while that is good.
        if (shown.IsAsking && (!shown.CanRollOut || !ReferenceEquals(shown.Asked, preview)))
        {
            shown.IsAsking = false;
        }

        shown.CommandText = target.Run?.Text ?? string.Empty;
        shown.Notice = controller.NoticeOf(target.Id);

        shown.IsRunning = activity == Activity.Running;
        var isOver = activity == Activity.None && run is { Dismissed: false };
        shown.RunText = shown.IsRunning ? "Rolling out …"
            : isOver ? $"{OutcomeText(run!.Outcome)} {TimeZoneInfo.ConvertTime(run.EndedAt ?? run.StartedAt, timeProvider.LocalTimeZone):yyyy-MM-dd HH:mm}. {run.Detail}"
            : null;
        shown.IsRunSuccess = isOver && run!.Outcome == RunOutcome.Succeeded;
        shown.IsRunProblem = isOver && run!.Outcome != RunOutcome.Succeeded;
        shown.CanDismiss = isOver;
        shown.Output = controller.RunLogOf(target.Id) is { Version: > 0 } log ? log.Text : null;
    }

    private static string Lines(string text)
    {
        var count = text.Split('\n').Length;
        return count == 1 ? "1 line" : $"{count} lines";
    }

    private static string OutcomeText(RunOutcome outcome) => outcome switch
    {
        RunOutcome.Succeeded => "Succeeded",
        RunOutcome.Failed => "Failed",
        RunOutcome.TimedOut => "Timed out",
        RunOutcome.Cancelled => "Cancelled",
        RunOutcome.Interrupted => "Interrupted",
        _ => "Started",
    };

    [RelayCommand]
    private void OpenSettings() => commands.OpenSettings();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Preview(TargetViewModel item) => controller.PreviewAsync(item.Id);

    [RelayCommand]
    private void Ask(TargetViewModel item)
    {
        Update();
        if (!item.CanRollOut || controller.Targets.FirstOrDefault(target => target.Id == item.Id) is not { } target)
        {
            return;
        }

        item.Asked = controller.PreviewOf(item.Id);
        item.Question = $"Roll out {target.Name} now?";
        item.QuestionDetail = $"Everything in the preview of {Clock(item.Asked!.At)} above goes out."
            + (target.LookAgain ? " It looks once more first and stops if anything changed." : string.Empty);
        item.IsAsking = true;
    }

    [RelayCommand]
    private void CancelAsk(TargetViewModel item) => item.IsAsking = false;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Confirm(TargetViewModel item)
    {
        if (item is { IsAsking: true, Asked: { } seen })
        {
            item.IsAsking = false;
            await controller.RunAsync(item.Id, seen);
        }
    }

    [RelayCommand]
    private void Abort(TargetViewModel item) => controller.Cancel(item.Id);

    [RelayCommand]
    private void Dismiss(TargetViewModel item) => controller.Dismiss(item.Id);
}
