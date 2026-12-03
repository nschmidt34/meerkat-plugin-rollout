using System.Text.Json.Serialization;
using Meerkat.Plugins.Rollout.Programs;

namespace Meerkat.Plugins.Rollout.Settings;

/// <summary>Something that can be rolled out: how to see what it would bring, and how to do it.</summary>
public sealed class RolloutTarget
{
    public const int DefaultFreshMinutes = 10;
    public const int DefaultTimeoutMinutes = 30;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    /// <summary>Prints everything that would be rolled out, and changes nothing that matters.</summary>
    public CommandSpec? Preview { get; set; }

    public CommandSpec? Run { get; set; }

    /// <summary>A machine of the shared list, in whose menu the target appears; null for none.</summary>
    public string? MachineId { get; set; }

    /// <summary>How long a preview allows to roll out.</summary>
    public int FreshMinutes { get; set; } = DefaultFreshMinutes;

    public int TimeoutMinutes { get; set; } = DefaultTimeoutMinutes;

    /// <summary>Run the preview once more right before rolling out and stop if it says something else.</summary>
    public bool LookAgain { get; set; } = true;

    [JsonIgnore]
    public bool IsReady => Preview is { IsSet: true } && Run is { IsSet: true };

    /// <summary>Changes with the programs, so that a preview does not allow something else.</summary>
    [JsonIgnore]
    public string Fingerprint => string.Join('\u001e', Of(Preview), Of(Run));

    private static string Of(CommandSpec? command) =>
        command is null ? string.Empty : string.Join('\u001f', new[] { command.Program }.Concat(command.Arguments));
}

public enum RunOutcome
{
    Running,
    Succeeded,
    Failed,
    TimedOut,
    Cancelled,

    /// <summary>Meerkat or the widget stopped while it ran: how far it got is not known.</summary>
    Interrupted,
}

/// <summary>The last rollout of a target. What the program printed is not kept.</summary>
public sealed class RunRecord
{
    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public RunOutcome Outcome { get; set; }

    public string? Detail { get; set; }

    public bool Dismissed { get; set; }
}

public sealed class RolloutSettings
{
    public List<RolloutTarget> Targets { get; set; } = [];

    public Dictionary<string, RunRecord> Runs { get; set; } = [];
}
