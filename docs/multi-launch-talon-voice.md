# Multi-launch from a single Talon Voice command (issue #102)

One voice command can start several applications/links at once. The feature reuses the
existing launcher data; **no schema change or migration was needed**.

## What already existed (and is reused)

| Piece | Where |
| --- | --- |
| `Launcher` table (name, command line, working directory, arguments ...) | `DataAccessLibrary/Models/Launcher.cs` |
| `MultipleLauncher` table (`ID`, `Description`) - a named group | `DataAccessLibrary/Models/MultipleLauncher.cs` |
| `LauncherMultipleLauncherBridge` table (`ID`, `LauncherID`, `MultipleLauncherID`) - links a launcher to a group | `DataAccessLibrary/Models/LauncherMultipleLauncherBridge.cs` |
| Create/maintain groups and links | Multiple Launchers page (`/multiplelaunchers`) |
| Services already registered in VoiceAdmin and every WinForms window | `LauncherService`, `LauncherMultipleLauncherBridgeDataService` |

The tables are created by the `InitialSQLiteSchema` migration, so existing databases already
contain them (and any groups you had before).

## What was missing (and is added here)

The data and the editing UI survived, but **nothing executed a group** - the old launch path was not
wired to the current WinForms/Talon entry point.

1. `LauncherProcessStarter` - UI-free "start one launcher" logic (same rules as `LauncherTable`).
2. `LauncherService.FindMultipleLauncherAsync / LaunchMultipleByNameAsync / LaunchMultipleByIdAsync` -
   resolve a group by description (exact, case-insensitive, otherwise shortest partial match) and
   start every linked launcher in the order they were linked. Uncached, so edits apply immediately.
3. **Launch All** button (plus a visible status message) on the Multiple Launchers page.
4. `WinFormsApp/MultiLaunchCommand.cs` + a short hook at the top of `Program.Main`: a headless
   command line entry point for Talon. It does not show a window and does not use the single-instance
   pipe, so it works whether or not the tray app is running. Results are written to
   `logs/multilaunch.log` next to the executable; a message box appears only on failure.

## Talon setup

Command line (matches the existing `/Launcher /<category>` style):

```
WinFormsApp.exe /MultiLaunch "/Morning Setup"
```

`MultiLaunch`, `MultipleLaunch`, `MultiLauncher` and `MultipleLauncher` are all accepted as the first
argument. Everything after it is joined into the group description.

See `docs/open_application_example.py` (`run_application_voice_admin_windows_forms_multi_launch`) and
`docs/voice_admin_commands_example.talon` (`multi launch {user.text}`).

## Notes / not done

- Markdown (`.md`) launchers open via the shell in multi-launch; the in-app Markdown viewer routing in
  `LauncherTable` needs a UI and is not used headlessly.
- `LauncherTable.ProcessLaunching` still contains its own copy of the start logic; it can be switched to
  `LauncherProcessStarter` as a follow-up.
- The code was written against the repository without being compiled or run in this session; please build
  and try one group end-to-end.
