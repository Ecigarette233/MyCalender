# MyCalender v1.0

A small, transparent desktop calendar for Windows x64. Plan a week, edit tasks in place and keep sticky notes beside your calendar. The interface is in Simplified Chinese.

![Month view rendered with sample tasks](docs/calendar.png)

## Quick start

1. Download `MyCalender-Setup-x64.exe` and the matching `.sha256` file from this repository's Releases once published. You can also [build from source](CONTRIBUTING.md).
2. On Windows with .NET Framework 4.8 or later, choose two separate writable folders. The program directory must be empty. The data directory can hold an existing MyCalender calendar. Neither directory may contain the other.
3. Launch `MyCalender.exe`. Double-click a day, enter a task and click the check mark. Enter adds a row. Ctrl+Enter saves. Esc cancels.
4. Click the note icon beside the navigation arrows to create a note, change its appearance or manage existing notes. Drag the title to move it. Closing a note hides it. Use the manager to reopen or delete it.

The installer is unsigned. It uses the existing Windows desktop runtime and does not install a separate SDK. To verify the downloaded file in PowerShell, compare `(Get-FileHash .\MyCalender-Setup-x64.exe -Algorithm SHA256).Hash` with the published checksum.

## What you can do

| Area | Controls |
| --- | --- |
| Calendar | Switch month and week at top left. Settings include rolling weeks, a rolling row, week numbers, teaching weeks, Monday or Sunday start, weekday filtering and month gaps. |
| Tasks | Set a color, bold text, time, reminder and completion. Drag to reschedule. Right-click to copy, complete, delete or set a day's background. Clear a row to remove it. |
| Recurrence | Daily, weekly, monthly, yearly, weekdays, Chinese workdays and a study schedule. Changes to series text and style are shared. Completion and skipping belong to one occurrence. |
| Desktop | Drag the header or resize the edges. The menu offers a position and size mode with confirm and cancel, position lock, tray hiding, content hiding and printing. |
| Notes | Notes save after a short pause. The first visible note shows countdowns. Global note settings control color, opacity and text size. |
| Holidays | Bundled mainland China schedules for 2025–2027. Green marks indicate days off. Orange marks indicate make-up workdays. Without a schedule the workday rule uses Monday through Friday. |

[Settings preview](docs/settings.png) · [Note manager preview](docs/notes.png)

| Shortcut | Action |
| --- | --- |
| Page Up / Page Down | Previous or next page |
| Home | Return to today |
| Ctrl+N | Edit today's tasks |
| Ctrl+F | Find tasks by title |
| Ctrl+B | Toggle bold in the editor |
| Ctrl+Z / Ctrl+Y | Undo or redo in the main calendar (up to 40 changes per session) |

## Move to a new computer

Use **导出存档** in the main menu. Copy the resulting `MyCalender-YYYYMMDD.json` file to the other computer. Open **导入存档** in MyCalender v1.0 or later and review the counts before confirming. Import replaces the current calendar. Export the destination calendar first if you want to keep it. Ctrl+Z can undo an import during the same session.

The file contains tasks, recurrence, completion, reminders, sticky notes and day colors. Machine preferences, cached holidays and undo history stay local. The archive is plain text. Keep it private.

For manual transfer, exit the app on both machines using its tray menu. Back up the destination data directory. Copy the source `tasks.json` into the destination data directory with the same name. You may also copy a menu export there and rename it to `tasks.json`. Keep the destination's `data.path` and `settings.json`. For an upgrade, close the old app, install into a fresh program folder and choose the existing data folder. Back up first. MyCalender v1.0 reads version 2 files and writes version 3 when saving. Older apps cannot open version 3.

## Storage and privacy

- The program folder holds the executable, dependencies, bundled holiday files, notices and `data.path`. The data folder holds `tasks.json`, `settings.json`, previous versions ending in `.bak` and optional annual holiday cache files. Advanced settings can copy your data to a new empty folder, leaving the original in place.
- The app tries a local backup when a file is missing or malformed. Keep an independent archive for recovery. To uninstall, exit and remove only the program folder. Retain the separate data directory.
- Online holiday refresh is enabled by default. The app requests a public year file from [holiday-cn](https://github.com/NateScarlet/holiday-cn) via jsDelivr with GitHub as fallback. Turn off online updates in advanced settings for offline use. Tasks and notes are never included in holiday requests.
- Reminders require the app to be running and Windows notifications enabled. Hiding calendar contents suppresses reminder balloons. Hiding content is a display option, not encryption or access control.

## Development and licensing

See [building, testing and releases](CONTRIBUTING.md) and the [architecture notes](docs/architecture.md).

[MIT license](LICENSE). Holiday data is distributed under [NateScarlet's MIT license](src/Assets/Holidays/LICENSE). The installer includes dependency notices and the holiday license.
