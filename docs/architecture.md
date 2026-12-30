# Architecture

MyCalender is a Windows desktop process with a WPF UI and a local JSON store. The app uses one UI dispatcher and a session mutex. Commands, view changes and file commits run on the UI thread. Holiday refresh and version checks use asynchronous HTTP requests. Keep large changes measurable because saving an agenda still serializes the full file.

| Component | Responsibility |
| --- | --- |
| `src/App.xaml.cs` | Single instance, startup recovery and main window creation |
| `src/Ai` | MCP stdio relay, local pipe transport, request validation and calendar operations |
| `src/Views/AiAccess.cs` and `plugin/plugin.json` | Consent dialogs, client configuration and local plugin export |
| `src/Calendar/Models.cs` | Settings, date layout, recurrence, tasks, notes and the agenda |
| `src/Calendar/TaskIndex.cs` | Group single tasks by day, evaluate recurrence on demand and compare visible days |
| `src/Calendar/Actions.cs` and `CalendarView.cs` | Save changes, undo and redo, render cells, drag and drop |
| `src/Views` | Main window, editor, schedule form, preferences, notes, menus and search |
| `src/Views/Widgets.cs` | Shared desktop window layout, card commands and management lists for cards and templates |
| `src/Services/Displays.cs`, `DisplayLayout.cs` and `src/Views/DesktopLayout.cs` | Monitor discovery, placement calculations and desktop window restoration |
| `src/Views/Notes.cs` and `NoteList.cs` | Note windows and delayed saves, checklist rows and a single reusable editor per note |
| `src/Views/BatchEditor.cs` and `Templates.cs` | Configure reusable columns and defaults, validate rows and save a batch in one undoable commit |
| `src/Views/Countdowns.cs` | Display standalone goals and derive linked cards from unfinished tasks |
| `src/Services/Updates.cs` | Fetch a stable release tag from the project repository and compare numeric versions |
| `src/Services` | Local storage, public holiday retrieval, reminder timing and native window behavior |
| `installer` and `scripts` | Folder validation, deployment and packaging |
| `tests` | Repeatable desktop and installer checks |

### Local AI access

The MCP client starts the same executable with `--mcp`. This process relays stdio to the running calendar over a local named pipe. Each connection starts without a grant. The first tool call asks the user to choose read-only, confirm each write (default), or automatic execution. A read-only default also blocks elevated grants. Disconnecting revokes all grants.

The calendar validates requests and applies changes through the same commit and undo path as the UI. Automatic execution skips the write preview. It still requires a connection grant and cannot delete an entire recurring series in a single call.

### Display changes

The newest of eight profiles comes first in `settings.json`. Each key combines monitor identifiers, pixel resolutions and effective DPI. A monitor can move to the left of the primary or change its work area without losing its layout. Placements store offsets and sizes in device-independent units relative to the monitor's work area. The calendar uses the empty GUID. Other windows use their existing item IDs. Profiles stay out of exported agendas.

At startup and after a burst of display changes, the UI maps each placement to physical pixels. The calendar follows work area proportions. Cards retain their logical size where possible. Missing screens fall back to the primary display. Automatic moves leave the source profile and agenda intact. Desktop layout mode temporarily unlocks visible cards and suspends per-card writes. Enter saves all positions to the active profile. Escape or a display change discards the draft and restores previous locks. Normal card drags still update the active profile.

For hardware verification, try a 150% laptop and a 100% external display on its left. Arrange cards on both, unplug the external display while editing, reconnect it, then restart with both attached. Check that text survives, the saved positions return and dialogs stay accessible. Repeat after changing the primary display and rotating the external monitor.

## Change flow

The WPF window is a partial class split by interaction. The calendar rules, index and storage are separate types. The application intentionally keeps the UI small enough to navigate without a dependency injection framework. A partial file still shares mutable window state. Keep new business rules in independently testable classes.

1. Create a replacement agenda using new collections for changed data. Never mutate a list shared with a previous snapshot.
2. Save a temporary file in the same folder, flush it and replace the target. After a successful write, commit the new snapshot and update session history.
3. Rebuild the task index only for task changes. Compare the tasks of visible dates and refill affected cells. Keep the rest of the grid intact. A change to a recurring task refreshes the affected series dates.
4. Schedule the next reminder or midnight. Notes use a short save delay. Calendar opacity changes update the shared brush. Widget preferences leave the calendar grid intact.

The startup worker loads the agenda and local holiday schedule during WPF initialization. It hands both to the UI dispatcher before the first calendar layout. The tray initializes after rendering unless a reminder is immediately due. Empty days avoid building task containers. Countdown cards retain their controls until their content or the day changes.

The day editor and the task menu use the same occurrence removal rule. Only an explicit series deletion removes every occurrence. Removing a task-linked countdown clears its card and preserves its task. Hiding a widget keeps the entire record. All three actions use the same agenda history.

## File contract

`data.path` selects the data directory. `settings.json` holds machine preferences. `tasks.json` and menu exports use the same schema. Version 4 adds `Templates` and standalone `Goals` to `Tasks`, `Notes` and `Tints`. A linked countdown stores its style on the task itself. The reader converts the legacy `Note` field into one note. Older calendars upgrade on save. Dates use `yyyy-MM-dd`. Future versions are rejected. Preserve compatibility fixtures when changing the schema.

Each note stores one item per line in `Text`. `CheckedLines` contains zero-based line numbers. `Pinned` controls whether the window stays on top. The editor tracks completion on each row and recomputes indices at save time.

Version 5 adds `Pictures`. Each picture occupies an empty, unchecked line and references a SHA-256 identifier. Originals live in the selected data directory as `note-image-<id>.bin`. The app loads thumbnails for visible notes. On normal shutdown it retains images referenced by the current calendar or any retained backup. Picture exports use one ZIP containing `tasks.json` and the referenced originals. Import reads only expected entries and verifies their contents. Calendars without images still save and export as version 4 JSON.

The current format stores local calendar times without a timezone. Exported JSON is readable and unencrypted. The app keeps up to three earlier saves in `tasks.json.bak`, `.bak.2` and `.bak.3`. Recovery checks them in order and preserves an unreadable primary file. Settings retain a single backup. A manual import replaces the agenda after confirmation. Holiday updates never require a task upload.

## Installation

Installed builds check GitHub for stable tags. After explicit consent, the app downloads the installer and checksum for the same tag, checks SHA-256 and assembly version, then starts the installer and exits. The user can cancel during download. Verification and installer startup run off the UI thread. The checksum detects corruption but shares the same trust boundary as the release. The installer waits for exit, acquires the app mutex, stages files in the installation directory and replaces only package entries. If a replacement fails, it restores previous files in reverse order. The restarted app removes the temporary installer. There is no background service. An interrupted power supply may still require a manual repair.

Packaging embeds a list of published program files in the uninstaller. Setup creates the selected directories and writes the data location to `data.path`. Uninstall checks the desktop shortcut target before removing it. Removing data requires a separate confirmation and a check against the current path. Cleanup uses specific file names and leaves unrelated files in place.
