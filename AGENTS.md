# Notes for coding assistants

This project is a plugin for [Meerkat](https://github.com/dominique-boerner/meerkat) 2.x on Linux and Windows,
from one code base. Meerkat loads the assembly from its plugins
folder; every public class in it that implements `IOverlayWidget` becomes a widget. The contracts come as
the packages `DominiqueBoerner.Meerkat.*` from nuget.org, or from the source tree named by `MeerkatSource`;
read their types instead of guessing them, and `docs/building-widgets.md` of Meerkat for how they are meant
to be used. See [README.md](README.md) for building and installing.
`Meerkat.Plugins.Rollout/Meerkat.Plugins.Rollout.xml` is what the plugin says about itself and its entry in
the registry of Meerkat: keep it true. `Version` in the project is what a release tag `v…` has to name, see
`.github/workflows/release.yml`.

## Commands

- `dotnet test Meerkat.Plugins.Rollout.slnx -c Release` runs the tests. They need no display; the programs in
  them are stand-ins, and where the real runner is tested it starts `tests/Meerkat.Plugins.Rollout.TestTool`,
  one small program that is the same on both systems (no `sh`, `printf` or `seq`).
- `dotnet build Meerkat.Plugins.Rollout/Meerkat.Plugins.Rollout.csproj -c Release -t:InstallPlugin` installs
  the plugin for the user. Do not run it, and do not end Meerkat, without being asked.

## Rules

- **One code base for Linux and Windows.** No `#if`; where the systems differ, ask `OperatingSystem.IsWindows()`
  at run time. Keep tests free of what only one system has.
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
  output to what the plugin alone needs, and keep it the same for the same sources. Never write into the folder
  of the plugin.
