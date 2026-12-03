using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Programs;

namespace Meerkat.Plugins.Rollout.Settings;

/// <summary>The settings of the widget, shared by what runs and what is set up.</summary>
public sealed class RolloutSettingsSource
{
    private readonly IWidgetSettingsStore _store;
    private RolloutSettings? _current;

    public RolloutSettingsSource(IWidgetSettingsStore store)
    {
        _store = store;
        store.Reloaded += (_, _) =>
        {
            _current = null;
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Raised when the user changed the targets.</summary>
    public event EventHandler? Changed;

    public RolloutSettings Current => _current ??= Complete(_store.Load<RolloutSettings>(RolloutWidget.WidgetId));

    public RolloutTarget? Find(string id) => Current.Targets.FirstOrDefault(target => target.Id == id);

    /// <summary>Saves what the user changed.</summary>
    public void Edit(Action<RolloutSettings> change)
    {
        Remember(change);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saves what the widget learned by itself.</summary>
    public void Remember(Action<RolloutSettings> change)
    {
        var settings = Current;
        change(settings);
        _store.Save(RolloutWidget.WidgetId, settings);
    }

    // A settings file written by hand may say null or leave things out.
    private static RolloutSettings Complete(RolloutSettings settings)
    {
        settings.Targets ??= [];
        settings.Runs ??= [];
        settings.Targets.RemoveAll(target => string.IsNullOrEmpty(target?.Id));
        foreach (var target in settings.Targets)
        {
            target.Name ??= string.Empty;
            Complete(target.Preview);
            Complete(target.Run);
        }

        return settings;
    }

    private static void Complete(CommandSpec? command)
    {
        if (command is not null)
        {
            command.Program ??= string.Empty;
            command.Arguments ??= [];
            command.Arguments.RemoveAll(argument => argument is null);
        }
    }
}
