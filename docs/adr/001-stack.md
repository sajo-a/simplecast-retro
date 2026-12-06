# ADR-001: Stack and packaging

Status: accepted (M0) · Date: 2026-12-06

## Context

The customer is a small business that needs a reliable double-click Windows program
that works offline, keeps its data between sessions, and could later have a mobile
companion. Criteria, in order: Windows packaging quality, antivirus behaviour,
offline use, reuse on mobile, build effort.

## Decision

- **.NET 10 (LTS) and C#**, one process, published as a self-contained single-file
  `win-x64` exe.
- **Terminal.Gui 2.6.0** for the text UI, pinned for v1 and upgraded only between
  milestones.
- **Microsoft.Data.Sqlite 10.0.x** for storage: one database file per installation.
- **MiniExcel 2.0** to write Excel files. To read files: ExcelDataReader (adds
  legacy `.xls`, which MiniExcel and ClosedXML cannot read) and CsvHelper. Both
  were added in M1. CsvHelper is pinned to 33.1: version 34 is a rewrite with a
  different API.
- **`RetroPlanner.Data`** holds the database, imports, undo and forecast runs, and references the engine. It references no UI
  or export library (a unit test enforces this), so imports are tested without a screen.
- **`RetroPlanner.Engine`** is a separate class library with no UI, database or
  file-format references. A unit test enforces this.

## Options considered

| Option | Strengths | Trade-offs |
| --- | --- | --- |
| .NET + Terminal.Gui (chosen) | Native single-file exe, fast start-up; engine reusable in a .NET MAUI app | Charts are drawn by hand; the TUI library releases often |
| Python + Textual | Fastest iteration, built-in charts, strong AI ecosystem | One-file exes draw more antivirus warnings; mobile needs a full port |
| Tauri + existing JavaScript | Reuses the web tool's engine and UI | Web look rather than a true TUI; the JS engine needs rework anyway |

## Consequences and findings from M0

- **Native libraries.** SQLite (`e_sqlite3.dll`) and Terminal.Gui's `libonigwrap.dll`
  are native. A true single file needs `IncludeNativeLibrariesForSelfExtract`, which
  unpacks them to a per-user temp folder on first run. This is the behaviour to watch
  for antivirus flags. `--smoke-test` proves the packed SQLite works.
- **Size.** About 39 MB compressed. Trimming and Native AOT are deferred until the
  dependencies are proven compatible.
- **Data location.** `%LOCALAPPDATA%\RetroPlanner` by default, because the exe folder
  may be read-only or temporary. A `RetroPlanner.portable` marker file switches to a
  folder beside the exe.
- **Console size.** Both Windows Terminal and the classic console open at 120 × 30, so
  screens are designed for that size.
- **Terminal.Gui configuration.** The library reads optional user config files
  (`~/.tui`, `./.tui`, `TUI_CONFIG`). Colour schemes are set in code with
  `SchemeManager.AddScheme`, which survives configuration reloads. Glyph overrides
  set through runtime config did not take effect in 2.6.0, so dialogs use plain
  `[ OK ]` buttons built in code.
