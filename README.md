# SimpleCast RetroPlanner

A free, offline Windows program that turns a small business's sales history into
monthly SKU forecasts, safety stock and reorder suggestions, in a DOS-era text-mode
interface.

> **Status: M0 shell.** The app opens with its menu bar, F-key bar and About screen,
> and ships as one self-contained `.exe`. Organisations, imports and forecasting
> arrive in milestones M1–M3.

## Privacy

RetroPlanner makes no network connections. Your data stays in the .db file you choose.

There is no telemetry, no update check and no sign-in. You can verify this with a
firewall: `RetroPlanner.exe` makes no outbound connections. Windows itself
(SmartScreen, Defender) may check a downloaded file; that traffic comes from Windows,
not from RetroPlanner.

## Running it

- Windows 10 or 11, x64. Nothing else needs to be installed.
- Double-click `RetroPlanner.exe`. It runs in Windows Terminal or the classic console.
- The screen is designed for the default console size of 120 × 30 characters.

| Key | Action |
| --- | --- |
| F1 | About / Help |
| F10 | Menu |
| Alt+X | Exit |

The mouse works too. More keys arrive with the features behind them.

### Where data is kept

By default: `%LOCALAPPDATA%\RetroPlanner\retroplanner.db`.

**Portable mode:** put an empty file named `RetroPlanner.portable` beside the exe and
data is kept in a `data` folder beside the exe instead (useful on a USB stick).
Don't run the exe from inside a zip file: Windows unpacks it to a temporary folder
that is later deleted.

### Unsigned exe warning

The exe is not code-signed yet, so Windows SmartScreen may show
"Windows protected your PC". Choose **More info → Run anyway**. Check the download
against the SHA-256 checksum published with each release first.

## Building from source

Needs the .NET 10 SDK.

```powershell
dotnet build
dotnet test
dotnet publish src/RetroPlanner -p:PublishProfile=win-x64
```

The last command writes `publish\win-x64\RetroPlanner.exe`, a single self-contained
file. Check that the packaged exe can use its database and Excel libraries:

```powershell
.\publish\win-x64\RetroPlanner.exe --smoke-test
```

It prints `RESULT: PASS` and exits with code 0. `--version` prints the version.

## Project layout

| Path | What it is |
| --- | --- |
| `src/RetroPlanner` | The app: text UI, data access, import and export |
| `src/RetroPlanner.Engine` | Forecasting and inventory-planning maths. No UI, database or file-format references, so it can be tested alone |
| `tests/RetroPlanner.Tests` | xUnit tests |
| `fixtures` | Language-neutral golden test cases (synthetic data) shared by every port of the engine |
| `docs/methods` | The maths, with worked examples |
| `docs/adr` | Architecture decision records |

## Licence

MIT. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
