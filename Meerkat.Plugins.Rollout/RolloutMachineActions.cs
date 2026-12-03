using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Settings;

namespace Meerkat.Plugins.Rollout;

/// <summary>
/// "Roll out …" for a machine that targets are bound to. It only opens the tab and starts the preview:
/// rolling out is confirmed there, below what it would bring.
/// </summary>
public static class RolloutMachineActions
{
    public const string ActionId = "rollout";

    public static IReadOnlyList<WidgetMachineAction> For(WidgetMachine machine, RolloutController controller, Func<string, WidgetActionResult> open)
    {
        var targets = Of(machine.Id, controller);
        if (!machine.IsOnline || targets.Count == 0)
        {
            return [];
        }

        var only = targets.Count == 1 ? targets[0] : null;
        return
        [
            new WidgetMachineAction
            {
                Id = ActionId,
                Title = only is null ? "Roll out …" : $"Roll out {only.Name} …",
                SearchTitle = "Roll out to a server",
                Chooser = only is not null ? null : new WidgetMachineChooser
                {
                    LoadingText = "Reading the targets …",
                    ChooseText = "Preview",
                    Load = _ => Task.FromResult(new WidgetMachineChoices(
                        "What do you want to roll out?",
                        [.. Of(machine.Id, controller).Select(target => new WidgetMachineChoice(target.Id, target.Name))])),
                },
                Run = (choice, _) => Task.FromResult(
                    (only?.Id ?? choice?.Id) is { } id ? open(id) : WidgetActionResult.Failure("Nothing was chosen.")),
            },
        ];
    }

    private static List<RolloutTarget> Of(string machineId, RolloutController controller) =>
        [.. controller.Targets.Where(target => target.MachineId == machineId && target.IsReady)];
}
