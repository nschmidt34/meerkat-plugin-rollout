# Notes for coding assistants

This project is a plugin for [Meerkat](https://github.com/dominique-boerner/meerkat) on Linux. It needs the
draft pull requests #50 and #60 there, neither merged; it was built against the branch
`pr/10-machine-menu-entries-v2` of <https://github.com/nschmidt34/meerkat>, commit `c55bc43`. Meerkat
loads the assembly from its plugins folder; every public class in it that implements `IOverlayWidget`
becomes a widget. The contracts come from the source tree of Meerkat named by `MeerkatSource`; read
its types instead of guessing them, and `docs/building-widgets.md` there for how they are meant to be
used. See [README.md](README.md) for building, behaviour and settings.

## Commands

- `dotnet test Meerkat.Plugins.Rollout.slnx -c Release` runs the tests. They need no display; the programs in
  them are stand-ins, apart from a few tests with harmless programs such as `printf` and `sh`.
- `dotnet build Meerkat.Plugins.Rollout/Meerkat.Plugins.Rollout.csproj -c Release -t:InstallPlugin` installs
  the plugin for the user. Do not run it, and do not end Meerkat, without being asked.

## Rules

- **Never run a preview or run program of a real setup while developing.** They roll out to real systems.
- Nothing is rolled out without a preview that worked, is shown in full and is fresh, and a confirmation
  below it. Menus, the action search and alerts may start a preview, never a rollout.
- Only exit code 0 is success. Where the outcome is not known, say so.
- Start programs without a shell, every argument as one argument.
- Do not store what programs print.
- Nothing about anybody's own setup (host names, paths, domains) belongs in this repository.
- Do not change the id of the widget (`rollout`) or the meaning of its settings.
- Meerkat creates the widget with the services of its shell: keep one public constructor that asks for
  those only.
- Meerkat brings the contracts, Avalonia and the toolkit; they are built against, not copied. Keep the
  output to what the plugin alone needs, and keep it the same for the same sources: a Meerkat with plugin
  approval approves exactly these files. Never write into the folder of the plugin.
