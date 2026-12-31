using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Programs;
using Meerkat.Plugins.Rollout.Views;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Rollout.Settings;

#pragma warning disable CS0618 // Meerkat still shows such a page; moving to IOverlayWidget.Settings is open.
public sealed class RolloutSettingsPage : IWidgetSettingsPage
#pragma warning restore CS0618
{
    private readonly RolloutSettingsSource _source;
    private readonly RolloutController _controller;
    private readonly MachineRegistry _machines;
    private readonly IOverlayCommands _commands;
    private WeakReference<RolloutSettingsPageViewModel>? _viewModel;

    public RolloutSettingsPage(RolloutSettingsSource source, RolloutController controller, MachineRegistry machines, IOverlayCommands commands)
    {
        _source = source;
        _controller = controller;
        _machines = machines;
        _commands = commands;

        // A machine entered while the settings are open is offered here right away.
        machines.Changed += (_, _) =>
        {
            if (_viewModel?.TryGetTarget(out var viewModel) == true)
            {
                viewModel.ShowMachines();
            }
        };
        controller.Changed += (_, _) =>
        {
            if (_viewModel?.TryGetTarget(out var viewModel) == true)
            {
                viewModel.ShowActivity();
            }
        };
    }

    public Control CreateView()
    {
        var viewModel = new RolloutSettingsPageViewModel(_source, _controller, _machines, _commands.OpenMachines);
        _viewModel = new WeakReference<RolloutSettingsPageViewModel>(viewModel);
        return new RolloutSettingsView { DataContext = viewModel };
    }
}

/// <summary>A target as the list of the settings shows it.</summary>
public sealed class TargetRow(RolloutTarget target)
{
    public string Id { get; } = target.Id;

    public string Name { get; } = target.Name;

    public string Details { get; } = target.Run?.Text ?? string.Empty;
}

/// <summary>Asked before a target is removed while it rolls out.</summary>
public sealed record RemovalQuestion(string Id, string Question);

/// <summary>A machine to bind a target to; without an id, none.</summary>
public sealed record MachineChoice(string? Id, string Name);

/// <summary>A target being entered or changed. Nothing is stored until it is saved and everything holds.</summary>
public sealed partial class TargetEditorViewModel : ObservableObject
{
    private readonly string _id;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _previewProgram;

    [ObservableProperty]
    private string _previewArguments;

    [ObservableProperty]
    private string _runProgram;

    [ObservableProperty]
    private string _runArguments;

    [ObservableProperty]
    private IReadOnlyList<MachineChoice> _machines = [];

    [ObservableProperty]
    private MachineChoice? _machine;

    [ObservableProperty]
    private string _freshMinutes;

    [ObservableProperty]
    private string _timeoutMinutes;

    [ObservableProperty]
    private bool _lookAgain;

    [ObservableProperty]
    private string? _problem;

    private string? _machineId;

    public TargetEditorViewModel(RolloutTarget target, bool isNew)
    {
        _id = target.Id;
        _machineId = target.MachineId;
        Heading = isNew ? "NEW TARGET" : "CHANGE TARGET";
        _name = target.Name;
        _previewProgram = target.Preview?.Program ?? string.Empty;
        _previewArguments = target.Preview?.ArgumentLines ?? string.Empty;
        _runProgram = target.Run?.Program ?? string.Empty;
        _runArguments = target.Run?.ArgumentLines ?? string.Empty;
        _freshMinutes = Number(target.FreshMinutes);
        _timeoutMinutes = Number(target.TimeoutMinutes);
        _lookAgain = target.LookAgain;
    }

    public string Heading { get; }

    public string Id => _id;

    /// <summary>Offers the machines there are now, keeping the one that was chosen.</summary>
    public void Offer(IReadOnlyList<SshMachine> machines)
    {
        var chosen = Machine is null ? _machineId : Machine.Id;
        List<MachineChoice> choices = [new(null, "No machine"), .. machines.Select(machine => new MachineChoice(machine.Id, machine.DisplayName))];
        Machines = choices;
        Machine = choices.FirstOrDefault(choice => choice.Id == chosen) ?? choices[0];
        _machineId = Machine.Id;
    }

    /// <summary>The target as entered, or null with <see cref="Problem"/> saying what is wrong.</summary>
    public RolloutTarget? Build()
    {
        Problem = null;
        if (string.IsNullOrWhiteSpace(Name))
        {
            return Wrong("Enter a name.");
        }

        if (string.IsNullOrWhiteSpace(PreviewProgram) || string.IsNullOrWhiteSpace(RunProgram))
        {
            return Wrong("Both programs are needed: nothing is rolled out without a preview.");
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var program in new[] { PreviewProgram.Trim(), RunProgram.Trim() })
        {
            // A blank is fine in the path of a file that is there, looked for where it will be started.
            if (program.Contains(' ', StringComparison.Ordinal)
                && !ProgramRunner.FileExists(program, home))
            {
                return Wrong("Enter only the program in its field; the arguments go below, one per line.");
            }
        }

        if (!TryNumber(FreshMinutes, 1, 60, out var fresh))
        {
            return Wrong("Preview valid for: minutes from 1 to 60.");
        }

        if (!TryNumber(TimeoutMinutes, 1, 1440, out var timeout))
        {
            return Wrong("Stop after: minutes from 1 to 1440.");
        }

        return new RolloutTarget
        {
            Id = _id,
            Name = Name.Trim(),
            Preview = CommandSpec.From(PreviewProgram, PreviewArguments),
            Run = CommandSpec.From(RunProgram, RunArguments),
            MachineId = Machine?.Id,
            FreshMinutes = fresh,
            TimeoutMinutes = timeout,
            LookAgain = LookAgain,
        };
    }

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static bool TryNumber(string text, int least, int most, out int number) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= least && number <= most;

    private RolloutTarget? Wrong(string problem)
    {
        Problem = problem;
        return null;
    }
}

public sealed partial class RolloutSettingsPageViewModel : ObservableObject
{
    private readonly RolloutSettingsSource _source;
    private readonly RolloutController _controller;
    private readonly MachineRegistry _machines;
    private readonly Action _openMachines;

    [ObservableProperty]
    private bool _hasTargets;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    private TargetEditorViewModel? _editor;

    [ObservableProperty]
    private RemovalQuestion? _removal;

    public RolloutSettingsPageViewModel(RolloutSettingsSource source, RolloutController controller, MachineRegistry machines, Action openMachines)
    {
        _source = source;
        _controller = controller;
        _machines = machines;
        _openMachines = openMachines;
        ShowTargets();
    }

    public ObservableCollection<TargetRow> Targets { get; } = [];

    public bool IsEditing => Editor is not null;

    public void ShowMachines() => Editor?.Offer(_machines.Machines);

    /// <summary>The question about a removal only stands while the rollout it is about goes on.</summary>
    public void ShowActivity()
    {
        if (Removal is { } asked && !_controller.IsRollingOut(asked.Id))
        {
            Removal = null;
        }
    }

    private void ShowTargets()
    {
        Targets.Clear();
        foreach (var target in _source.Current.Targets)
        {
            Targets.Add(new TargetRow(target));
        }

        HasTargets = Targets.Count > 0;
    }

    private void Open(RolloutTarget target, bool isNew)
    {
        var editor = new TargetEditorViewModel(target, isNew);
        editor.Offer(_machines.Machines);
        Editor = editor;
    }

    [RelayCommand]
    private void Add() => Open(new RolloutTarget(), isNew: true);

    [RelayCommand]
    private void Edit(TargetRow row)
    {
        if (_source.Find(row.Id) is { } target)
        {
            Open(target, isNew: false);
        }
    }

    [RelayCommand]
    private void Remove(TargetRow row)
    {
        // Removing stops a rollout, so that is asked first. Remove once more only asks again.
        if (_controller.IsRollingOut(row.Id))
        {
            Removal = new RemovalQuestion(row.Id, $"{row.Name} is rolling out. Remove it?");
            return;
        }

        Delete(row.Id);
    }

    [RelayCommand]
    private void ConfirmRemoval()
    {
        // The yes was to stopping a rollout: one that is over meanwhile is no longer covered by it.
        if (Removal is { } asked && _controller.IsRollingOut(asked.Id))
        {
            Delete(asked.Id);
        }

        Removal = null;
    }

    [RelayCommand]
    private void Keep() => Removal = null;

    private void Delete(string id)
    {
        if (Editor?.Id == id)
        {
            Editor = null;
        }

        _source.Edit(settings =>
        {
            settings.Targets.RemoveAll(target => target.Id == id);
            settings.Runs.Remove(id);
        });
        ShowTargets();
    }

    [RelayCommand]
    private void Save()
    {
        if (Editor?.Build() is not { } target)
        {
            return;
        }

        _source.Edit(settings =>
        {
            var index = settings.Targets.FindIndex(item => item.Id == target.Id);
            if (index < 0)
            {
                settings.Targets.Add(target);
            }
            else
            {
                settings.Targets[index] = target;
            }
        });
        Editor = null;
        ShowTargets();
    }

    [RelayCommand]
    private void Cancel() => Editor = null;

    [RelayCommand]
    private void OpenMachinesPage() => _openMachines();
}
