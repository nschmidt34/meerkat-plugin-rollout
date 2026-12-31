using Avalonia.Controls;
using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Programs;
using Meerkat.Plugins.Rollout.Settings;
using Meerkat.Plugins.Rollout.ViewModels;
using Meerkat.Plugins.Rollout.Views;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Rollout;

/// <summary>What the widget reaches outside of Meerkat with; tests put their own in its place.</summary>
internal sealed record RolloutEnvironment(IProgramRunner Programs, TimeProvider TimeProvider)
{
    public static RolloutEnvironment OfThisComputer() => new(new ProgramRunner(), TimeProvider.System);
}

/// <summary>Rolls out with programs of the user: first everything it would bring, then a question, then the run.</summary>
public sealed class RolloutWidget : IOverlayWidget
{
    public const string WidgetId = "rollout";

    private readonly RolloutSettingsSource _source;
    private readonly RolloutController _controller;
    private readonly IOverlayCommands _commands;
    private readonly RolloutViewModel _viewModel;
    private readonly RolloutSettingsPage _settingsPage;
    private string _offered = string.Empty;
    private bool _isRunning;
    private RolloutView? _view;
    private RolloutHeaderView? _headerView;

    /// <summary>Meerkat creates the widget of a plugin with the services it offers; the rest is built here.</summary>
    public RolloutWidget(IWidgetSettingsStore settingsStore, IOverlayCommands overlayCommands, MachineRegistry machines)
        : this(settingsStore, overlayCommands, machines, RolloutEnvironment.OfThisComputer())
    {
    }

    internal RolloutWidget(
        IWidgetSettingsStore settingsStore,
        IOverlayCommands overlayCommands,
        MachineRegistry machines,
        RolloutEnvironment environment)
    {
        _commands = overlayCommands;
        _source = new RolloutSettingsSource(settingsStore);
        _controller = new RolloutController(_source, environment.Programs, environment.TimeProvider);
        _viewModel = new RolloutViewModel(_controller, machines, overlayCommands, environment.TimeProvider);
        _settingsPage = new RolloutSettingsPage(_source, _controller, machines, overlayCommands);
        _controller.Changed += (_, _) => Publish();
        _source.Changed += (_, _) =>
        {
            _controller.DropOutdated();
            Publish();
        };
        machines.Changed += (_, _) => _viewModel.Update();
    }

    public event EventHandler? StatusChanged;

    public string Id => WidgetId;

    public string Title => "Rollout";

    public string Icon => "";

    public Control View => _view ??= new RolloutView { DataContext = _viewModel };

    public Control HeaderView => _headerView ??= new RolloutHeaderView { DataContext = _viewModel };

#pragma warning disable CS0618 // Meerkat still shows such a page; moving to IOverlayWidget.Settings is open.
    public IWidgetSettingsPage SettingsPage => _settingsPage;
#pragma warning restore CS0618

    public WidgetStatus? Status { get; private set; }

    public IReadOnlyList<WidgetAlert> Alerts { get; private set; } = [];

    /// <summary>Only the preview is offered in the search: rolling out needs what it shows.</summary>
    public IReadOnlyList<WidgetAction> Actions => !_isRunning || !_controller.Targets.Any(target => target.IsReady) ? [] :
    [
        new WidgetAction
        {
            Id = "preview",
            Title = "Preview a rollout",
            TargetPrompt = "Choose a target …",
            Targets = () =>
            [
                new WidgetActionTargetGroup(
                    "Targets",
                    [.. _controller.Targets.Where(target => target.IsReady).Select(target => new WidgetActionTarget(target.Id, target.Name))]),
            ],
            Run = (target, _) => Task.FromResult(Open(target?.Id ?? string.Empty)),
        },
    ];

    internal RolloutViewModel ViewModel => _viewModel;

    internal RolloutController Controller => _controller;

    public IReadOnlyList<WidgetMachineAction> GetMachineActions(WidgetMachine machine) =>
        _isRunning ? RolloutMachineActions.For(machine, _controller, Open) : [];

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _isRunning = true;
        _controller.Start();
        Publish();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _isRunning = false;
        await _controller.StopAsync();
        _viewModel.Stop();
    }

    private WidgetActionResult Open(string id)
    {
        if (!_isRunning || _source.Find(id) is not { IsReady: true })
        {
            return WidgetActionResult.Failure("This target is not set up any more.");
        }

        _commands.ShowWidget(WidgetId);

        // What is already running is only shown.
        _ = _controller.PreviewAsync(id);
        return WidgetActionResult.Done;
    }

    private void Publish()
    {
        _viewModel.Update();
        var (status, alerts) = RolloutReport.Of(_controller);

        // The menus of machines follow what is bound to them.
        var offered = string.Join('\n', _controller.Targets.Where(target => target.IsReady).Select(target => $"{target.MachineId} {target.Id} {target.Name}"));
        if (status == Status && alerts.SequenceEqual(Alerts) && offered == _offered)
        {
            return;
        }

        Status = status;
        Alerts = alerts;
        _offered = offered;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
