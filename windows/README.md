# Salon for Windows

The Windows 10/11 port of Salon: a tray app that hangs a public-domain museum work on every monitor. It implements the same contract as the macOS app, [`docs/behaviour.md`](../docs/behaviour.md), and follows the plan in [`docs/windows-port.md`](../docs/windows-port.md).

## Layout

| Path | What |
|---|---|
| `src/Salon.Core/` | `net10.0` class library: models, sources, picker, schedule, storage, palette and rendering (SkiaSharp). No Windows APIs, so it builds and tests on Linux and macOS too. |
| `src/Salon.App/` | `net10.0-windows10.0.19041.0` WinUI 3 app, packaged as a single-project MSIX (x64 and arm64). |
| `tests/Salon.Core.Tests/` | xUnit tests. They read the shared fixtures and test vectors in `../SalonCoreTests/Fixtures/`, the same files the Swift tests read. |
| `packaging/` | The test-certificate script, `Install.cmd` / `install.ps1`, `Uninstall.cmd` and the icon generator. |

## Install a test build

1. Open the latest green **Windows** run under the repository's Actions tab (or the latest `win-v*` pre-release) and download the `Salon-Windows-…` artifact.
2. Unzip it and double-click **`Install.cmd`**. Accept the administrator prompt: it trusts that build's test certificate and installs the package for your processor.
3. Salon starts and appears in the notification area. A work is hung within a minute.

To remove it, double-click **`Uninstall.cmd`** in the same folder.

Requirements: Windows 10 version 1809 (build 17763) or later, x64 or Arm64. Nothing else: the .NET runtime and the Windows App SDK are inside the package.

## Build and test

Core and tests, on any OS with the .NET 10 SDK:

```bash
dotnet test windows/tests/Salon.Core.Tests
```

The app, on Windows with the .NET 10 SDK (Visual Studio 2022 or later with the WinUI workload is optional):

```powershell
dotnet build windows/src/Salon.App -c Debug -p:Platform=x64
```

Run it from Visual Studio (set `Salon.App` as the startup project, `x64`, *Salon.App (Package)*), or build an MSIX as CI does: see `.github/workflows/windows.yml` and `packaging/`.

When it runs unpackaged (a plain `dotnet run`), Salon keeps its data in `%LOCALAPPDATA%\Salon`; packaged, in the package's `LocalState` folder.

## Keeping both apps in step

Change `docs/behaviour.md` and the vectors in `SalonCoreTests/Fixtures/Vectors/` first, then both codebases. Both the Windows and the macOS workflows must be green to merge.
