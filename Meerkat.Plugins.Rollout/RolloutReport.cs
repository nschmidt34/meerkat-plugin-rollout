using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Settings;

namespace Meerkat.Plugins.Rollout;

/// <summary>What the status bar and the cards say. Nothing, while there is nothing to tell.</summary>
public static class RolloutReport
{
    public static (WidgetStatus? Status, IReadOnlyList<WidgetAlert> Alerts) Of(RolloutController controller)
    {
        var alerts = new List<WidgetAlert>();
        var failed = 0;
        var unknown = 0;
        foreach (var target in controller.Targets)
        {
            // A rollout the user stopped is their choice; it is only shown on the page.
            if (controller.RunOf(target.Id) is not { Dismissed: false } run)
            {
                continue;
            }

            if (run.Outcome is RunOutcome.Failed or RunOutcome.TimedOut)
            {
                failed++;
                alerts.Add(new WidgetAlert(WidgetSeverity.Error, $"Rollout of {target.Name} failed", run.Detail ?? string.Empty, run.EndedAt ?? run.StartedAt));
            }
            else if (run.Outcome == RunOutcome.Interrupted)
            {
                unknown++;
                alerts.Add(new WidgetAlert(
                    WidgetSeverity.Warning, $"Rollout of {target.Name}: outcome unknown", run.Detail ?? string.Empty, run.EndedAt ?? run.StartedAt));
            }
        }

        var isRunning = controller.Targets.Any(target => controller.ActivityOf(target.Id) is Activity.Running or Activity.LookingAgain);
        var status = failed > 0 ? new WidgetStatus("Rollout", failed == 1 ? "failed" : $"{failed} failed", WidgetSeverity.Error)
            : isRunning ? new WidgetStatus("Rollout", "running", WidgetSeverity.Ok)
            : unknown > 0 ? new WidgetStatus("Rollout", "unknown", WidgetSeverity.Warning)
            : null;
        return (status, alerts);
    }
}
