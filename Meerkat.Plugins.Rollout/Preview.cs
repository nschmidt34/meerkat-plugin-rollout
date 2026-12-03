using System.Text.RegularExpressions;
using Meerkat.Plugins.Rollout.Programs;

namespace Meerkat.Plugins.Rollout;

/// <summary>What a run of the preview program showed.</summary>
public sealed partial class Preview
{
    /// <summary>A line of this form names what was looked at; the run program receives the value.</summary>
    public const string PinPrefix = "ROLLOUT-PIN:";

    /// <summary>The environment variable of the run program that holds the pin.</summary>
    public const string PinVariable = "MEERKAT_ROLLOUT_PIN";

    private Preview(DateTimeOffset at, string fingerprint, string text, string output, string? pin, string? problem)
    {
        At = at;
        Fingerprint = fingerprint;
        Text = text;
        Output = output;
        Pin = pin;
        Problem = problem;
    }

    /// <summary>When the program was started: what it shows is at least this old.</summary>
    public DateTimeOffset At { get; }

    public string Fingerprint { get; }

    /// <summary>Everything it printed, as shown.</summary>
    public string Text { get; }

    /// <summary>Standard output alone, which a second look is compared with.</summary>
    public string Output { get; }

    public string? Pin { get; }

    /// <summary>Why this preview does not allow to roll out; null if it does.</summary>
    public string? Problem { get; }

    public bool ShowsTheSameAs(Preview other) => Output == other.Output && Pin == other.Pin;

    public static Preview From(DateTimeOffset at, string fingerprint, string text, ProgramResult result, TimeSpan timeout)
    {
        var pins = result.Output.Split('\n')
            .Where(line => line.StartsWith(PinPrefix, StringComparison.Ordinal))
            .Select(line => line[PinPrefix.Length..].Trim())
            .Distinct()
            .ToList();
        var pin = pins is [var only] && PinValue().IsMatch(only) ? only : null;
        var problem = result.End switch
        {
            ProgramEnd.NotStarted => result.Problem ?? "The preview program could not be started.",
            ProgramEnd.TimedOut => $"The preview did not finish within {timeout.TotalMinutes:0} minutes.",
            ProgramEnd.Cancelled => "The preview was stopped.",
            _ when result.ExitCode != 0 => $"The preview ended with exit code {result.ExitCode}.",
            _ when result.IsOutputIncomplete => "The preview is too long to be shown in full, or could not be read to its end. What is not shown cannot be approved.",
            _ when string.IsNullOrWhiteSpace(result.Output) => "The preview printed nothing, so there is nothing to look at.",
            _ when pins.Count > 0 && pin is null => $"The preview printed a {PinPrefix} line that cannot be used.",
            _ => null,
        };
        return new Preview(at, fingerprint, text, result.Output, pin, problem);
    }

    [GeneratedRegex(@"^[A-Za-z0-9._:/+-]{1,128}$")]
    private static partial Regex PinValue();
}
