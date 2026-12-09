# Meerkat.Plugins.Rollout

The widget "Rollout" (id `rollout`) for [Meerkat](https://github.com/dominique-boerner/meerkat), loaded as a
plugin. It rolls out with programs of your own, and shows first what that would bring.

This is an independent project, not affiliated with or endorsed by the Meerkat project.

## What it does

A **target** has a name and two programs:

- a **preview** program that prints everything that would be rolled out, and
- a **run** program that does it.

**Preview** runs the first and shows all it printed. Below it, **Roll out …** asks once more and shows the
command; after the yes, the run program starts and its output is shown as it comes. At the end the card says
how it really ended: succeeded (exit code 0), failed (with the exit code), timed out, cancelled, or
interrupted (outcome unknown).

A target may be bound to a machine of the shared *Machines* page: while the machine is online, "Roll out …"
is in its menu on the Server tab and in the action search. That only opens the Rollout tab and starts the
preview; nothing is ever rolled out from a menu.
This needs a Meerkat whose Server widget shows it, see [Requirements](#requirements).

## What it can change

**Whatever your programs can.** The plugin itself changes nothing on any machine; it starts the programs you
enter, as you, with your environment (including, for example, a running SSH agent). A run program can deploy,
overwrite, delete or restart anything those rights reach, here and on other machines, and the plugin cannot
undo it, nor tell what it did beyond its exit code and output.

- The **run** program starts only after a preview and a confirmation.
- The **preview** program starts **without a confirmation**: from the **Preview** button, from the menu of a
  machine and from the action search, and once more right before a run. The plugin cannot check that it only
  looks. Make sure it changes nothing that matters.
- **Stop**, quitting Meerkat, switching the widget off and removing a running target (the settings ask first)
  kill the local program, possibly in the middle of its work. So does taking its target out of the settings file
  by hand, without a question.
- The programs are entered in the settings of Meerkat. Whoever can change that settings file can change what
  the buttons start; the question before a run shows the command.
- It writes its settings into the settings file of Meerkat, see [What is stored](#what-is-stored).

## Requirements

- **Meerkat 2.0.0 or later** (widget contracts 2.x); an earlier Meerkat does not load this plugin. The downloads of
  Meerkat are for Windows; on Linux it is built from source, see [Install](#install).
- **Linux or Windows.** It is one plugin for both systems: the same assembly runs in Meerkat on either, and the
  tests run on both. Programs are taken by the rules of the system, see [Programs](#programs).
- **For what it offers on the Server tab, a Meerkat that shows it.** The plugin hands its actions for a machine to
  Meerkat through the contracts 2.0, but the Server widget of Meerkat 2.0.0 does not show them yet. *Roll out …* in
  the menu of a machine on the Server tab and in the action search appear only with a Meerkat whose Server widget
  does ([issue #46](https://github.com/dominique-boerner/meerkat/issues/46), [pull request
  #60](https://github.com/dominique-boerner/meerkat/pull/60), not merged when this was written). The plugin's own
  tab works without that.
- The .NET 10 SDK.
- On this computer: the programs you enter as preview and run program, and whatever they call. The plugin
  itself needs no other program, and nothing on other machines.
- The Server widget of Meerkat, only for the entry in the menu of a machine.

## Build

The contracts of Meerkat come as packages from nuget.org, so this repository is all it takes:

```sh
git clone https://github.com/nschmidt34/meerkat-plugin-rollout.git
cd meerkat-plugin-rollout
dotnet test Meerkat.Plugins.Rollout.slnx -c Release
```

To build against a source tree of Meerkat instead, give `-p:MeerkatSource=/full/path/to/meerkat`, or put a file
`Local.props` next to this README (kept out of git):

```xml
<Project>
  <PropertyGroup>
    <MeerkatSource>/full/path/to/meerkat</MeerkatSource>
  </PropertyGroup>
</Project>
```

## Install

Meerkat itself, if you do not run it yet: on Windows take the download, on Linux build it from source (the SDK it
asks for is 10.0.404 or later):

```sh
git clone --branch v2.0.0 https://github.com/dominique-boerner/meerkat.git
dotnet publish meerkat/src/Meerkat.App -c Release -o ~/meerkat-app
~/meerkat-app/Meerkat
```

Then quit Meerkat (its tray menu, or `~/meerkat-app/Meerkat quit`), install the plugin from the folder of this
repository, and start Meerkat again:

```sh
dotnet build Meerkat.Plugins.Rollout/Meerkat.Plugins.Rollout.csproj -c Release -t:InstallPlugin
```

This replaces the folder `~/.local/share/Meerkat/plugins/Meerkat.Plugins.Rollout` (below `$XDG_DATA_HOME` where that
is set) on Linux, the folder `Meerkat\plugins\Meerkat.Plugins.Rollout` below `%LocalAppData%` on Windows, or the
folder of that name below `-p:PluginsDirectory=…`. To remove the plugin, delete the folder.

**No approval step.** Meerkat loads plugins from that folder **without asking**.

A plugin runs inside Meerkat with all your rights, and Meerkat's secret store does not separate plugins from
each other. Read the code, or trust whoever you got it from.

## Usage and settings

Add a target on the settings page of the widget: a name, the preview and the run program with their arguments,
optionally a machine, how long a preview stays valid, after how many minutes a run is stopped, and whether to
look again right before running.

## Nothing runs without a fresh preview

- The preview must have ended with exit code 0, printed something, and be shown in full (up to 2000 lines or
  200,000 characters). Otherwise there is nothing to confirm.
- It allows a rollout for 10 minutes from its start (1 to 60, per target), and only once.
- Changing a program or argument of the target drops it.
- Right before running, the preview program runs **once more** (can be switched off per target). If its
  standard output differs, nothing is rolled out; the new preview is shown to be read and confirmed. So keep
  clock times, durations and the like out of standard output, or put them on standard error.
- Something can still arrive between that second look and the run. To close this gap, let the preview print a
  line `ROLLOUT-PIN: <value>`, such as the commit it listed (letters, digits and `._:/+-`, up to 128). The run
  program receives the value in the environment variable `MEERKAT_ROLLOUT_PIN` and can roll out exactly that,
  or refuse if things moved on. This only helps if your script does so.

## Programs

Programs are started **without a shell**: one program, and the arguments one per line, each handed over as it
is. No quoting, no `~`, no variables or pipes in arguments; put such things into a script of your own. The
program is a full path, a path starting with `~/` (on Windows `~\` too), or a name found in `PATH`. On Windows it
is a program (`.exe` or `.com`, the ending may be left out); a script such as `.cmd` or `.bat` is not started, as
`cmd.exe` would read its arguments once more, which is a shell: start it from a program of your own. It starts in
your home folder and gets no input, so it cannot ask for a password (for `ssh` use `-o BatchMode=yes`).

Success is exit code 0 and nothing else, so **a run script has to stop at its first error** (`set -euo
pipefail`) and, if "started" is not "works" for you, check that itself before it ends.

A preview is stopped after 5 minutes, a run after the time set for the target (30 minutes). A program that
leaves something behind holding its output open, such as a shared SSH connection, makes a preview incomplete:
use `-o ControlMaster=no` there.

**Do not quit Meerkat or switch the widget off while a rollout runs.** Both stop the local program; so does
**Stop**. What a local `ssh` started on another machine may or may not go on. After quitting or switching off,
the card says that the outcome is unknown; you have to look yourself. Should Meerkat be killed or end in another
way, the program may go on by itself or fail at its next output.

**Remove** in the settings asks first while the target rolls out, the second look included. **Stop and remove**
stops the local program, removes the target and keeps no record of the run; **Cancel** leaves both as they are.
If the rollout ends while the question is open, the question is taken back and nothing is removed. A running
preview alone is stopped by **Remove** without a question. Nor is there one when the settings are changed from
outside, such as by editing the settings file by hand: a target that is gone from there has its program stopped
at once.

## What the status bar says

Nothing while there is nothing to tell. A green "running" chip during a rollout. A failed or timed out rollout
is an error (red chip and card) until dismissed or another rollout of that target starts; one of unknown outcome
is a warning. A rollout you stopped yourself and a failed preview raise nothing; they are shown on the tab.

## What is stored

In the settings file of Meerkat under `WidgetSettings.rollout`: the targets (names, programs and arguments, the
machine id) and the outcome of the last run of each. No output. **Do not put secrets into arguments**, and mind
that preview and run output are shown on screen.

## What is tested and what is not

**Since the move to Meerkat 2.0.0** only this was done: the automated tests, against the packages of nuget.org
and against the source of Meerkat, and a trial on a virtual X server (Xvfb with openbox, not a real desktop):
the plugin, packed as a release packs it, was loaded by Meerkat built from the tag `v2.0.0` with an empty home
folder, was listed as active on the *Plugins* page and showed its tab. Nothing was set up there: no real
machine, printer or program was reached. On Windows the plugin, built from this source and put into the plugins folder, was loaded by Meerkat 2.7.0 built from its tag, was listed as active and showed its tab. Nothing was set up there: no real machine, printer or program was reached. **Any real use
described below was before the move**, with a build against the draft pull requests that led to Meerkat's Linux
app.

**Automated tests** use stand-ins: made-up preview and run programs inside the test process, and for the
program runner a few harmless programs such as `sh`, `printf`, `seq` and `sleep`.

**Real use**, on one computer with KDE Plasma on Wayland, with a private build of that draft with further
changes: on a real server **only Preview** was run.

**Never tried for real:** a rollout. No real roll-out has ever been run from the plugin; the run program meant
for it was only tried against a stand-in. The same goes for stopping or timing out a real run, what happens to
work on another machine then, and other desktops than KDE Plasma on Wayland. Try your own targets on something
that may break.

### Pictures

With `ROLLOUT_SHOTS=/some/folder` set, `dotnet test` also draws the tab and the settings with made-up targets
into that folder.

## No warranty

This is a private project, provided as is, without warranty of any kind and without any promise of support.
You use it at your own risk; see [LICENSE](LICENSE).

## License

MIT, see [LICENSE](LICENSE). What is taken from elsewhere is listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
