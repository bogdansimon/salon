# Salon for Windows

The Windows 10/11 port of Salon: a tray app that hangs a public-domain museum work on every monitor. It implements the same contract as the macOS app, [`docs/behaviour.md`](../docs/behaviour.md), and follows the plan in [`docs/windows-port.md`](../docs/windows-port.md).

## Layout

| Path | What |
|---|---|
| `src/Salon.Core/` | `net10.0` class library: models, sources, picker, schedule, storage, palette and rendering (SkiaSharp). No Windows APIs, so it builds and tests on Linux and macOS too. |
| `src/Salon.App/` | `net10.0-windows10.0.19041.0` WinUI 3 app, packaged as a single-project MSIX (x64 and arm64). |
| `tests/Salon.Core.Tests/` | xUnit tests. They read the shared fixtures and test vectors in `../SalonCoreTests/Fixtures/`, the same files the Swift tests read. |
| `packaging/` | `build-msix.ps1` (test certificate, MSIX build and signing, install folder), `Install.cmd` / `install.ps1`, `Uninstall.cmd`, the folder's `README.txt`, and the icon generator `make-icons.py`. |

## Install a test build

1. Open the latest green **Windows** run under the repository's Actions tab (or the latest `win-v*` pre-release) and download the `Salon-Windows-…` artifact.
2. Unzip it and double-click **`Install.cmd`**. Accept the administrator prompt: it trusts that build's test certificate. The package for your processor is then installed for your account.
3. Salon starts and appears in the notification area. A work is hung within a minute.

Installing a newer build the same way upgrades Salon in place and keeps its settings and collection. To remove it (with its data and the test certificates), double-click **`Uninstall.cmd`** in the same folder.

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

Run it from Visual Studio (set `Salon.App` as the startup project, `x64`, *Salon.App (Package)*), or build the MSIX packages as CI does (below).

## Packaging

`packaging/build-msix.ps1` is what the `package` job in `.github/workflows/windows.yml` runs, and it works the same on a PC with the .NET 10 SDK and the Windows SDK (for `signtool`):

```powershell
./windows/packaging/build-msix.ps1 -BuildNumber 0          # -Platforms x64 for one platform only
```

It writes `artifacts/Salon-Windows-<version>-<shortsha>/` with `Salon_x64.msix`, `Salon_arm64.msix`, `SalonTest.cer`, `Install.cmd`, `install.ps1`, `Uninstall.cmd` and `README.txt`. Along the way it:

- creates a **throwaway** self-signed code-signing certificate, `CN=Salon Test` (the manifest's `Publisher`), exports it to a temporary PFX with a random password, and deletes the PFX and the private key at the end. Only the public `SalonTest.cer` is kept. No repository secrets are needed. The signature has no timestamp: a build installs while its certificate is valid (2 years), and an installed Salon keeps running after that.
- sets the MSIX version to `Version` from `Directory.Build.props` plus the build number (CI: the run number), e.g. `1.0.0.42`, for the build only;
- builds each package with `dotnet build -p:GenerateAppxPackageOnBuild=true -warnaserror`, signs it with `signtool`, and checks the packaged name, publisher, version and architecture.

CI uploads the folder as the run's artifact (30 days) and then, as a best-effort check that doesn't fail the run, installs the x64 package on the runner with `install.ps1`, checks that Salon is still running 20 s after launch, and uninstalls it. On a `win-v*` tag, a `release` job attaches the zipped folder to a GitHub pre-release.

**Elevation.** `Install.cmd` and `Uninstall.cmd` run `install.ps1` without elevation. The script asks for administrator approval only for the certificate step (Local Machine › Trusted People), in a separate hidden PowerShell, and installs or removes the package itself as the user who double-clicked. That way Salon is always installed for that user, even when the UAC prompt is answered with another account's administrator credentials, and errors stay in the window, which pauses at the end. Because the package name and publisher never change, installing a build signed by a newer test certificate is an upgrade that keeps the user's data.

### Without CI

If the workflow can't be used, build the packages in Visual Studio 2022 or later with the WinUI application development workload: open `windows/Salon.Windows.sln`, set `Salon.App` as the startup project, then *Package and Publish › Create App Packages › Sideloading*, choose x64 and arm64, and sign with a `CN=Salon Test` certificate. Trust that certificate in Local Machine › Trusted People before installing the `.msix`.

When it runs unpackaged (a plain `dotnet run`), Salon keeps its data in `%LOCALAPPDATA%\Salon`; packaged, in the package's `LocalState` folder.

## Microsoft Store (hidden listing)

The test build above is blocked when Smart App Control is on, because its certificate is self-made. The Store signs packages with Microsoft's certificate, so the Store version runs anywhere. Salon has a hidden Store listing (direct link only) for that reason. `packaging/build-store.ps1` builds the unsigned `Salon.msixbundle` to upload; CI runs it on every push once `packaging/store-identity.json` is filled in. The setup, the submission answers and the listing text are in [docs/store-listing.md](../docs/store-listing.md).

## Keeping both apps in step

Change `docs/behaviour.md` and the vectors in `SalonCoreTests/Fixtures/Vectors/` first, then both codebases. Both the Windows and the macOS workflows must be green to merge.
