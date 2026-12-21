# MyCalender v1.1

A small, transparent desktop calendar for Windows x64. Plan a week, edit tasks in place and keep sticky notes beside your calendar. The interface is in Simplified Chinese.

![Month view rendered with sample tasks](docs/calendar.png)

## Quick start

1. Download [MyCalender-Setup-x64.exe](https://github.com/Ecigarette233/MyCalender/releases/latest/download/MyCalender-Setup-x64.exe) and the matching [checksum](https://github.com/Ecigarette233/MyCalender/releases/latest/download/MyCalender-Setup-x64.exe.sha256). You can also [build from source](CONTRIBUTING.md).
2. On Windows with .NET Framework 4.8 or later, choose two separate writable folders. The program directory must be empty. The data directory can hold an existing MyCalender calendar. Neither directory may contain the other. Review the paths shown before clicking **安装**. Setup creates missing folders at installation time. You can turn off the desktop shortcut or automatic launch. The completion dialog shows both paths.
3. Launch `MyCalender.exe`. Double-click a day, enter a task and click the check mark. Enter adds a row. Ctrl+Enter saves. Esc cancels.
4. Click the note icon beside the navigation arrows and choose **新建便签**. Double-click a row to edit it. Enter starts another item, Backspace removes an empty row and Esc finishes editing. Paste multiple lines to create several items at once.

The installer is unsigned. It uses the existing Windows desktop runtime and does not install a separate SDK. To verify the downloaded file in PowerShell, compare `(Get-FileHash .\MyCalender-Setup-x64.exe -Algorithm SHA256).Hash` with the published checksum.

## What you can do

| Area | Controls |
| --- | --- |
| Calendar | Switch month and week at top left. Settings include rolling weeks, a rolling row, week numbers, teaching weeks, Monday or Sunday start, weekday filtering and month gaps. |
| Tasks | Set a color, bold text, time, reminder and completion. Drag to reschedule. Right-click to copy, complete, delete or set a day's background. Clear a row to remove it. |
| Recurrence | Daily, weekly, monthly, yearly, weekdays, Chinese workdays and a study schedule. Changes to series text and style are shared. Completion and skipping belong to one occurrence. |
| Desktop | Drag the header or resize the edges. The menu offers a position and size mode with confirm and cancel, position lock, tray hiding, content hiding and printing. |
| Notes | Check off individual items. Drag the header to move a note or use the pin to keep it on top. The gear opens appearance settings, note management and the hide command. Changes save automatically. The first visible note shows countdowns. |
| Holidays | Bundled mainland China schedules for 2025–2027. Green marks indicate days off. Orange marks indicate make-up workdays. Without a schedule the workday rule uses Monday through Friday. |

[Settings preview](docs/settings.png) · [Checklist preview](docs/note.png) · [Note manager preview](docs/notes.png) · [Batch editor](docs/batch.png)

| Shortcut | Action |
| --- | --- |
| Page Up / Page Down | Previous or next page |
| Home | Return to today |
| Ctrl+N | Edit today's tasks |
| Ctrl+F | Find tasks by title |
| Ctrl+B | Toggle bold in the editor |
| Ctrl+Z / Ctrl+Y | Undo or redo in the main calendar (up to 40 changes per session) |

## Add a batch of tasks

Choose **批量添加任务** from the main menu or right-click a day. Enter one item per row or paste a spreadsheet into an empty task name field. Use the columns below in order. The last two columns are optional unless you enable a reminder, which requires a time.

| Task | Date | Time | Location |
| --- | --- | --- | --- |
| Mathematics | 2027-01-08 | 09:30 | A101 |
| English | 2027-01-10 | 14:00 | B302 |

Set a shared prefix, reminder and color as needed. Choosing a batch color resets all row colors. Click an individual swatch to override it. Ctrl+Enter saves the batch. Invalid dates and duplicate tasks block the whole save. One Ctrl+Z in the main calendar undoes the batch.

## Updates

Starting with v1.1, the app checks the public GitHub Releases API at launch. It sends the app version and no calendar data. Only a newer stable release triggers a prompt. Accepting opens the download page. Installation remains manual. Use **日历设置 → 关于** to check manually or turn off startup checks. For offline use, also disable holiday refresh.

Before upgrading, export a backup and note your data folder under **日历设置 → 高级**. Exit the old app from the tray, choose an empty program folder and select the original data directory. Check your tasks and notes before removing the old app. Keep **同步删除本地数据** unchecked when removing any version that shares this folder.

## Move to a new computer

Use **导出存档** in the main menu. Copy the resulting `MyCalender-YYYYMMDD.json` file to the other computer. Open **导入存档** in MyCalender v1.0 or later and review the counts before confirming. Import replaces the current calendar. Export the destination calendar first if you want to keep it. Ctrl+Z can undo an import during the same session.

The file contains tasks, recurrence, completion, reminders, sticky notes and day colors. Use v1.0.1 or later on both computers to preserve note checkmarks and pins. Older plain-text notes open with one unchecked item per line. Machine preferences, cached holidays and undo history stay local. The archive is plain text. Keep it private.

For manual transfer, exit the app on both machines using its tray menu. Back up the destination data directory. Copy the source `tasks.json` into the destination data directory with the same name. You may also copy a menu export there and rename it to `tasks.json`. Keep the destination's `data.path` and `settings.json`. For an upgrade, close the old app, install into a fresh program folder and choose the existing data folder. Back up first. MyCalender v1.0 reads version 2 files and writes version 3 when saving. Older apps cannot open version 3.

## Uninstall

Exit MyCalender from the system tray. Run `Uninstall.exe` in the installed program folder. By default it removes the installed files and the matching desktop shortcut and keeps your data. To erase the current calendar, select **同步删除本地数据**, check the displayed folder and confirm the permanent deletion. This removes the current calendar, notes, settings, automatic backups and holiday cache. Separately exported archives and previous data locations remain untouched. After the uninstaller exits, Windows PowerShell removes its executable and the program folder if empty. If PowerShell is blocked, the uninstaller may remain.

Version 1.0 did not include an uninstaller. To upgrade from 1.0, export a backup, exit the old app and install into a new program folder using the existing data folder. Verify the calendar before removing the old program files.

## Storage and privacy

- The program folder holds the executable, dependencies, bundled holiday files, notices and `data.path`. The data folder holds `tasks.json`, `settings.json`, previous versions ending in `.bak` and optional annual holiday cache files. Advanced settings can copy your data to a new empty folder, leaving the original in place.
- The app tries a local backup when a file is missing or malformed. Keep an independent archive for recovery.
- Online holiday refresh is enabled by default. The app requests a public year file from [holiday-cn](https://github.com/NateScarlet/holiday-cn) via jsDelivr with GitHub as fallback. Turn off online updates in advanced settings for offline use. Tasks and notes are never included in holiday requests.
- Reminders require the app to be running and Windows notifications enabled. Hiding calendar contents suppresses reminder balloons. Hiding content is a display option, not encryption or access control.

## Development and licensing

See [building, testing and releases](CONTRIBUTING.md) and the [architecture notes](docs/architecture.md).

[MIT license](LICENSE). Holiday data is distributed under [NateScarlet's MIT license](src/Assets/Holidays/LICENSE). The installer includes dependency notices and the holiday license.
