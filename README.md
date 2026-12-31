# Silverdash360 Update

A plugin for [Silverdash360](https://github.com/Digiex/Silverdash360) 1.1.0 on the Xbox 360 that updates it to the
latest version.

Silverdash360 1.1.0 can't update itself on the console. It downloads the new version, and then says the update was
not installed. 1.1.0 is built as one file, `default.xex`, which the dashboard keeps open while it runs, and the console
doesn't let a running program move a file it has open. Its updater moves every file of the old version aside before
placing the new one; the move of `default.xex` is refused, and it puts everything back.

The PC version of 1.1.0 updates itself and doesn't need this.

## Using it

1. In Silverdash360 1.1.0, open the store and install **Silverdash360 Update** (Plugins).
2. Restart Silverdash360 when the store asks.
3. The update begins by itself after that restart, and the footer says how the download goes. Should it fail, choose
   **Silverdash360 Update** in Apps, or in settings, to try again: it begins by itself once for each release
   (`Data\silverdash-updater.txt` notes which; a `*` there has it always wait to be chosen, and a second line
   `from <address>` has releases looked for there in place of GitHub, for a test).

Silverdash360's own update page works too once the plugin is installed: its "update now" goes through the plugin,
with the page's own progress bar; the page shows that bar too when the plugin has begun by itself.
4. The screen goes dark for some seconds while the files are swapped, and the new version starts.

The version replaced is kept in the dashboard's `bak` folder, as 1.1.0's own updater would have left it. Settings,
covers, plugins and everything else that isn't the dashboard's own stay where they are.

Later versions update themselves. The store doesn't list this plugin there (`maxSilverdash`), and where it is still
installed it does nothing; it can be removed in the store.

Without the store: unzip the package into `Plugins\silverdash-updater` beside Silverdash360's `default.xex` and
restart the dashboard.

## How it works

The plugin runs inside 1.1.0 and has that version's updater do everything that works there: it finds the latest
release, downloads its zip, checks the size and SHA-256, and unpacks it into `_release\files`. Instead of moving the
files, it writes the moves down as a job, `updater\update.job`:

```
adk360-job 1
rmtree	bak
move	Assets/Digiex.png	bak/Assets/Digiex.png
move	_release/files/Assets/Digiex.png	Assets/Digiex.png
...
move	default.xex	bak/default.xex
move	_release/files/default.xex	default.xex
move	Silverdash360.dll	bak/Silverdash360.dll
move	_release/files/Silverdash360.dll	Silverdash360.dll
?rmtree	_release
```

A release that brings an updater of its own (1.2.0 and later have an `updater` folder) has that folder's files put
in place first, and they are left out of the job: its `updater.xex` is the program that runs. For a release without
one the plugin copies its own `updater.xex` there. It then starts it, which ends the dashboard. `updater.xex` is the
Xbox 360 ADK's small native program for this (`native\updater` there, where the job's format is written down): it
reads the whole job before the first step, does the steps while no file is in use, keeps count in `update.done` so a
job cut short by the power goes on where it stopped, and starts `default.xex`, now the new version.

If a step fails, the job stops there, the dashboard is started all the same, and `updater\updater.log` says which
step it was.

## Building

Needs the .NET 10 SDK, and for `updater.xex` the Xbox 360 ADK's source with an xsdk toolchain in WSL.

```powershell
.\build.ps1 -Silverdash ..\Silverdash360\dist\Silverdash360-Xbox360-1.1.0.zip
```

writes `dist\Silverdash360-Update-<version>.zip`. The plugin is compiled against 1.1.0's own `Silverdash360.dll`, which
the script takes from that release's zip, since it calls that version's updater, parts of it by name.

## Testing

`tests\console_test.py` runs the whole thing on a console, with nothing asked of GitHub: a copy of 1.1.0 in a folder of
the test's own installs the plugin from the store (an index of the test's, the package from a server on the PC),
updates through it to a later build (a stand-in release server), and the later build must be the one that runs, with
every file of its zip in place, the old version in `bak`, nothing of the swap left, and the plugin no longer listed
by its store.

```powershell
python tests\console_test.py --silverdash ..\Silverdash360 --console 192.168.1.20 --folder /Hdd1/Apps/Xz-UpdateTest `
    --from ..\Silverdash360\dist\Silverdash360-Xbox360-1.1.0.zip --to trial\Silverdash360-Xbox360-1.1.1.zip
```

## Licence

[PolyForm Noncommercial 1.0.0](LICENSE.md), as Silverdash360. The package's `Assets\licenses` has the notices of what
`updater.xex` is linked with.
