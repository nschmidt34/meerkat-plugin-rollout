using System.Globalization;
using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Programs;
using Meerkat.Plugins.Rollout.Settings;

namespace Meerkat.Plugins.Rollout;

public enum Activity
{
    None,
    Previewing,

    /// <summary>The second look right before rolling out.</summary>
    LookingAgain,
    Running,
}

/// <summary>
/// Previews and rolls out. Nothing runs without a preview that worked, is shown in full, is fresh and
/// belongs to the programs as they are set now. To be used on the UI thread.
/// </summary>
public sealed class RolloutController(RolloutSettingsSource source, IProgramRunner programs, TimeProvider timeProvider)
{
    internal static readonly TimeSpan PreviewTimeout = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, Job> _jobs = [];
    private readonly Dictionary<string, Preview> _previews = [];
    private readonly Dictionary<string, OutputLog> _previewLogs = [];
    private readonly Dictionary<string, OutputLog> _runLogs = [];
    private readonly Dictionary<string, string> _notices = [];
    private CancellationTokenSource _lifetime = new();

    public event EventHandler? Changed;

    public IReadOnlyList<RolloutTarget> Targets => source.Current.Targets;

    public bool IsAnyBusy => _jobs.Count > 0;

    public Activity ActivityOf(string id) => _jobs.TryGetValue(id, out var job) ? job.Activity : Activity.None;

    /// <summary>Whether a confirmed rollout is under way, from the second look on.</summary>
    public bool IsRollingOut(string id) => ActivityOf(id) is Activity.LookingAgain or Activity.Running;

    public Preview? PreviewOf(string id) => _previews.GetValueOrDefault(id);

    /// <summary>The output of the preview that is running or was last run.</summary>
    public OutputLog? PreviewLogOf(string id) => _previewLogs.GetValueOrDefault(id);

    /// <summary>The output of the rollout that is running or ran since Meerkat started.</summary>
    public OutputLog? RunLogOf(string id) => _runLogs.GetValueOrDefault(id);

    /// <summary>Why the last confirmed rollout did not start.</summary>
    public string? NoticeOf(string id) => _notices.GetValueOrDefault(id);

    public RunRecord? RunOf(string id) => source.Current.Runs.GetValueOrDefault(id);

    public DateTimeOffset ValidUntil(RolloutTarget target, Preview preview) =>
        preview.At + TimeSpan.FromMinutes(Math.Clamp(target.FreshMinutes, 1, 60));

    /// <summary>Whether the preview that is shown allows to roll out now.</summary>
    public bool CanRollOut(RolloutTarget target) =>
        target.IsReady
        && ActivityOf(target.Id) == Activity.None
        && PreviewOf(target.Id) is { Problem: null } preview
        && preview.Fingerprint == target.Fingerprint
        && timeProvider.GetUtcNow() < ValidUntil(target, preview);

    public void Start()
    {
        if (_lifetime.IsCancellationRequested)
        {
            _lifetime = new CancellationTokenSource();
        }

        // A rollout that was still going when Meerkat ended has no known outcome.
        var orphans = source.Current.Runs.Where(run => run.Value.Outcome == RunOutcome.Running && !_jobs.ContainsKey(run.Key)).ToList();
        if (orphans.Count > 0)
        {
            source.Remember(_ =>
            {
                foreach (var (_, record) in orphans)
                {
                    record.Outcome = RunOutcome.Interrupted;
                    record.EndedAt = timeProvider.GetUtcNow();
                    record.Detail = "It was still running when Meerkat or the widget stopped. How far it got is not known.";
                }
            });
        }
    }

    public async Task StopAsync()
    {
        await _lifetime.CancelAsync();
        await Task.WhenAll(_jobs.Values.Select(job => job.Done.Task).ToList());
        _previews.Clear();
    }

    /// <summary>Forgets what no longer belongs to the targets, and stops what belongs to none.</summary>
    public void DropOutdated()
    {
        foreach (var (id, preview) in _previews.ToList())
        {
            if (source.Find(id)?.Fingerprint != preview.Fingerprint)
            {
                _previews.Remove(id);
                _previewLogs.Remove(id);
            }
        }

        foreach (var (_, job) in _jobs.Where(job => source.Find(job.Key) is null).ToList())
        {
            job.Cancellation.Cancel();
        }
    }

    public void Cancel(string id)
    {
        if (_jobs.TryGetValue(id, out var job))
        {
            job.Cancellation.Cancel();
        }
    }

    public void Dismiss(string id)
    {
        if (ActivityOf(id) != Activity.None)
        {
            return;
        }

        _runLogs.Remove(id);
        _notices.Remove(id);
        if (RunOf(id) is { } record)
        {
            source.Remember(_ => record.Dismissed = true);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task PreviewAsync(string id)
    {
        if (source.Find(id) is not { IsReady: true } target || _jobs.ContainsKey(id) || _lifetime.IsCancellationRequested)
        {
            return;
        }

        using var job = new Job(Activity.Previewing, _lifetime.Token);
        _jobs[id] = job;
        try
        {
            _previews.Remove(id);
            _runLogs.Remove(id);
            _notices.Remove(id);
            var preview = await LookAsync(target, job);
            if (source.Find(id)?.Fingerprint == preview.Fingerprint)
            {
                _previews[id] = preview;
            }
        }
        finally
        {
            End(id, job);
        }
    }

    /// <summary>Rolls out. Whoever calls this has shown <paramref name="seen"/> to the user and asked.</summary>
    public async Task<WidgetActionResult> RunAsync(string id, Preview seen)
    {
        if (source.Find(id) is not { } target)
        {
            return WidgetActionResult.Failure("This target is gone. Nothing was rolled out.");
        }

        if (!ReferenceEquals(PreviewOf(id), seen) || !CanRollOut(target) || _lifetime.IsCancellationRequested)
        {
            return Refuse(target, "The preview is too old or no longer the one shown. Look again.");
        }

        using var job = new Job(target.LookAgain ? Activity.LookingAgain : Activity.Running, _lifetime.Token);
        _jobs[id] = job;
        try
        {
            _notices.Remove(id);

            // What is run is what was set when the user confirmed.
            var command = new CommandSpec { Program = target.Run!.Program, Arguments = [.. target.Run.Arguments] };
            var minutes = Math.Clamp(target.TimeoutMinutes, 1, 24 * 60);
            if (target.LookAgain)
            {
                var now = await LookAsync(target, job);
                if (job.Cancellation.IsCancellationRequested)
                {
                    return Refuse(target, "Stopped before it started.");
                }

                if (source.Find(id)?.Fingerprint != seen.Fingerprint)
                {
                    _previews.Remove(id);
                    return Refuse(target, "The programs of this target were changed meanwhile. Look again.");
                }

                if (now.Problem is not null)
                {
                    _previews[id] = now;
                    return Refuse(target, "The second look right before running failed.");
                }

                if (!now.ShowsTheSameAs(seen))
                {
                    _previews[id] = now;
                    return Refuse(target, "Something changed since you looked. Read the new preview and confirm again.");
                }
            }

            return await RollOutAsync(target, command, minutes, seen.Pin, job);
        }
        finally
        {
            End(id, job);
        }
    }

    private async Task<WidgetActionResult> RollOutAsync(RolloutTarget target, CommandSpec command, int minutes, string? pin, Job job)
    {
        var id = target.Id;
        var lifetime = _lifetime.Token;
        var log = new OutputLog();
        _runLogs[id] = log;

        // A preview allows one rollout, whatever becomes of it.
        _previews.Remove(id);
        _previewLogs.Remove(id);
        job.Activity = Activity.Running;
        var record = new RunRecord { StartedAt = timeProvider.GetUtcNow(), Outcome = RunOutcome.Running };

        // Written down before it starts: if Meerkat ends meanwhile, the next start knows about it.
        source.Remember(settings => settings.Runs[id] = record);
        Changed?.Invoke(this, EventArgs.Empty);

        var request = new ProgramRequest(command, TimeSpan.FromMinutes(minutes))
        {
            Environment = new Dictionary<string, string?> { [Preview.PinVariable] = pin },
        };
        ProgramResult result;
        try
        {
            result = await programs.RunAsync(request, log, job.Cancellation.Token);
        }
        catch (Exception exception)
        {
            result = new ProgramResult(ProgramEnd.NotStarted, -1, string.Empty, string.Empty, exception.Message);
        }

        var (outcome, detail) = result.End switch
        {
            ProgramEnd.NotStarted => (RunOutcome.Failed, $"{result.Problem} Nothing ran."),
            ProgramEnd.TimedOut => (RunOutcome.TimedOut, $"It did not finish within {minutes} minutes and was stopped. Part of it may have happened."),
            ProgramEnd.Cancelled when lifetime.IsCancellationRequested =>
                (RunOutcome.Interrupted, "The widget stopped while it ran. How far it got is not known."),
            ProgramEnd.Cancelled => (RunOutcome.Cancelled, "Stopped on your request. Part of it may have happened."),
            _ when result.ExitCode == 0 => (RunOutcome.Succeeded, "The run program ended with exit code 0."),
            _ => (RunOutcome.Failed, string.Create(CultureInfo.InvariantCulture, $"The run program ended with exit code {result.ExitCode}.")),
        };
        if (result.Problem is not null)
        {
            log.Add(result.Problem);
        }

        record.Outcome = outcome;
        record.Detail = detail;
        record.EndedAt = timeProvider.GetUtcNow();

        // Put in anew: the settings may have been read again meanwhile. Not for a target that is gone.
        source.Remember(settings =>
        {
            if (source.Find(id) is not null)
            {
                settings.Runs[id] = record;
            }
        });

        return outcome == RunOutcome.Succeeded
            ? WidgetActionResult.Success($"{target.Name}: rolled out. {detail}")
            : WidgetActionResult.Failure($"{target.Name}: the rollout did not succeed.", detail);
    }

    private async Task<Preview> LookAsync(RolloutTarget target, Job job)
    {
        var startedAt = timeProvider.GetUtcNow();
        var fingerprint = target.Fingerprint;
        var log = new OutputLog();
        _previewLogs[target.Id] = log;
        Changed?.Invoke(this, EventArgs.Empty);
        ProgramResult result;
        try
        {
            var request = new ProgramRequest(target.Preview!, PreviewTimeout)
            {
                Environment = new Dictionary<string, string?> { [Preview.PinVariable] = null },
            };
            result = await programs.RunAsync(request, log, job.Cancellation.Token);
        }
        catch (Exception exception)
        {
            result = new ProgramResult(ProgramEnd.NotStarted, -1, string.Empty, string.Empty, exception.Message);
        }

        return Preview.From(startedAt, fingerprint, log.Text, result, PreviewTimeout);
    }

    private WidgetActionResult Refuse(RolloutTarget target, string reason)
    {
        _notices[target.Id] = $"Nothing was rolled out. {reason}";
        Changed?.Invoke(this, EventArgs.Empty);
        return WidgetActionResult.Failure($"{target.Name}: nothing was rolled out.", reason);
    }

    private void End(string id, Job job)
    {
        _jobs.Remove(id);
        job.Done.TrySetResult();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Job(Activity activity, CancellationToken lifetime) : IDisposable
    {
        public Activity Activity { get; set; } = activity;

        public CancellationTokenSource Cancellation { get; } = CancellationTokenSource.CreateLinkedTokenSource(lifetime);

        public TaskCompletionSource Done { get; } = new();

        public void Dispose() => Cancellation.Dispose();
    }
}
