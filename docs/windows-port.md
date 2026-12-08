# Windows port plan

The brief for porting Salon to Windows in one run. It covers what to build, where it goes, how parity with macOS is kept, and how the installable test build is produced automatically.

Read `docs/behaviour.md` first. It is the contract both apps implement, and the Swift code is the reference behind it.

## Goal

A Windows 10/11 tray app that does everything the macOS app does, as defined in `docs/behaviour.md`, with the same design (`design/*.dc.html`). It ships as an **MSIX** package that:

1. a GitHub Actions run builds, tests, signs with a test certificate and uploads as a downloadable zip on every push that touches it, so it can be installed on a personal PC with one double-click, and
2. can later go to the Microsoft Store unchanged except for its identity values. The Store submission itself is **out of scope** for this run.

The macOS app must keep building and passing its tests. The only Mac-side changes in this run are additive: the shared test-vector tests and a macOS CI workflow.

## Repository layout

The Windows app lives in this repo, next to the Mac app:

```
salon/
  Salon/ SalonCore/ SalonCoreTests/      macOS (unchanged apart from the vector tests)
  SalonCoreTests/Fixtures/               scrubbed API responses: used by BOTH test suites
  SalonCoreTests/Fixtures/Vectors/       NEW: language-neutral test cases (JSON), used by BOTH
  design/                                visual source of truth for both
  docs/behaviour.md                      the shared spec
  windows/
    Salon.Windows.sln
    Directory.Build.props                common settings: nullable, warnings as errors, LangVersion
    global.json                          pins the .NET SDK (10.0.x, LTS)
    src/Salon.Core/                      net10.0 class library: NO Windows APIs (runs and tests on Linux)
    src/Salon.App/                       net10.0-windows10.0.19041.0, WinUI 3, single-project MSIX
    tests/Salon.Core.Tests/              xUnit, net10.0
    packaging/                           test-cert script, Install.cmd / install.ps1, Uninstall.cmd
    README.md                            build, run and install on Windows
  .github/workflows/windows.yml          NEW
  .github/workflows/mac.yml              NEW
```

Why one repo: the design, the API fixtures, the spec and the secrets protection (gitleaks) are shared. A feature is one PR with two halves rather than two PRs in two repos that drift apart.

## Stack

| Concern | Choice |
|---|---|
| Language and runtime | C# 13 / .NET 10 (LTS), self-contained |
| UI | WinUI 3 (Windows App SDK, latest stable), self-contained (`WindowsAppSDKSelfContained=true`) |
| Tray icon | `H.NotifyIcon.WinUI` (WinUI 3 has no tray API of its own) |
| Image decode, render and encode | SkiaSharp, in `Salon.Core`, so rendering is unit-tested on Linux. Use the `SkiaSharp.NativeAssets.Linux.NoDependencies` package for the test project. |
| JSON | `System.Text.Json` with converters that match the Swift format exactly (behaviour.md §5) |
| HTTP | `HttpClient` behind an `IHttpClient` seam, mirroring `HTTPClient.swift`. Tests use a fixture client like `FixtureHTTPClient.swift`. |
| Tests | xUnit |
| Packaging | Single-project MSIX for x64 and arm64 |

## How each macOS piece maps to Windows

| macOS (file) | Windows |
|---|---|
| `SalonCore/**` | `Salon.Core/**`, file for file, with the same names where sensible (`ArtworkPicker.cs`, `MetSource.cs`, …) |
| CoreGraphics and ImageIO (`WallpaperRenderer`, `Palette`, `ImageCache`) | SkiaSharp. Read EXIF orientation via `SKCodec.EncodedOrigin`. Shadows use `SKImageFilter.CreateDropShadow` with σ = blur / 2. Sampling: `SKSamplingOptions(SKCubicResampler.Mitchell)`. JPEG quality 92. |
| `KeychainStore` | `ISecretStore` in Core, `PasswordVault` in App. No source needs a key today: keep the seam, and show a key field only for sources with `RequiresApiKey`. |
| `WallpaperService` (`NSWorkspace.setDesktopImageURL`) | `IDesktopWallpaper` COM: `GetMonitorDevicePathAt` / `GetMonitorRECT` for each monitor, then `SetWallpaper(monitorId, path)` with `SetPosition(DWPOS_FILL)`. Size each render to the monitor's physical pixels. The DPI scale (for the shadow) comes from `GetDpiForMonitor / 96`. |
| `displayInfo` (menu bar and Dock insets) | `MonitorFromRect` + `GetMonitorInfo` (`rcMonitor` vs `rcWork`): the taskbar's thickness on the bottom edge becomes `bottomInset`, and on the top edge `topInset` |
| `hangOnActiveSpace` | Not needed if `IDesktopWallpaper` covers every virtual desktop. **Verify** on Windows 11. If it doesn't, re-apply on virtual-desktop switch. |
| `Scheduler` (Timer + wake) | `DispatcherQueueTimer` for due and retry times. Wake: `PowerManager` / `SystemEvents.PowerModeChanged` (Resume). Recompute after resume, because timers drift across sleep. |
| Screen changes | `SystemEvents.DisplaySettingsChanged`, debounced 350 ms |
| Theme change (neutral mat, tray icon) | `UISettings.ColorValuesChanged`, then re-render if `matStyle == neutral` and swap the tray icon variant |
| `HotKeyCenter` (Carbon) | `RegisterHotKey` on a message-only window. Default Ctrl+Alt+Win+N. Show an inline error if registration fails because another app holds it. |
| `LaunchAtLogin` (`SMAppService`) | `windows.startupTask` in the manifest. On first launch only, call `StartupTask.RequestEnableAsync()`, mirroring `applyDefaultOnce` and remembering that it was applied. Reflect `DisabledByUser` in Settings with a link to `ms-settings:startupapps`. |
| `ChangeNotifier` | `AppNotificationManager` (Windows App SDK): title, then "artist, date" |
| `AppPaths` | `ApplicationData.Current.LocalFolder.Path`. Use the **real** path: Explorer must be able to read the wallpaper file, and MSIX AppData redirection would hide a virtualised path from it. When unpackaged (dev runs), fall back to `%LOCALAPPDATA%\Salon`. |
| `MenuBarExtra` popover | A borderless, non-resizable `Window` (no title bar). Place it above the tray icon (or against the taskbar edge), with height capped to the work area minus 48 px. It hides when it loses focus. Opens on left click. |
| Right-click on tray | Context menu: Next work, Pause or Resume, Collection…, Settings…, Quit Salon |
| Collection window | A WinUI `Window` with an `ItemsView` / `GridView` gallery grouped by month, a segmented All/Saved control, an `AutoSuggestBox` search and an inspector pane |
| Settings window | A `NavigationView` with General, Artwork, Sources, Storage and About |
| `NSSavePanel` | `FileSavePicker`, initialised with the window handle |
| "Show in Finder" | "Show in File Explorer" (`Launcher.LaunchFolderPathAsync`) |
| `Theme.swift` tokens | `Themes/Tokens.xaml` (`ResourceDictionary` with Light and Dark theme dictionaries), using the same names and values. Views use tokens only. |
| Fonts | Bundle **Source Serif 4** (OFL, already the design's fallback) for the serif roles, and use Segoe UI Variable for the sans roles |
| App icon and tray icon | Generate the MSIX assets (`Square44x44Logo` with `targetsize-*` and `altform-unplated`, `Square150x150Logo`, `Wide310x150Logo`, `StoreLogo`, …) from `Salon/Resources/Assets.xcassets/AppIcon.appiconset/icon_512x512@2x.png`. Generate the tray `.ico` (16/20/24/32 px, light and dark variants) from `MenuBarIcon.svg`. Put the generator in `windows/packaging/` so it can be re-run. |
| `ScreenshotMode` | Optional `--screenshots <dir>` that renders the card, Collection and Settings from sandboxed sample data, so CI can upload UI screenshots. Stretch goal: see Phase 6. |

Wording changes on Windows (behaviour.md "Platform differences"):

- Mac → PC, Finder → File Explorer, Dock → taskbar.
- The "Keep clear of the menu bar" toggle is hidden.
- Shortcuts display as `Ctrl+Alt+Win+N`.
- The shortcut help reads "Must include Ctrl, Alt or Win".

## Shared test vectors (parity)

Create `SalonCoreTests/Fixtures/Vectors/` with one JSON file per area. Each file holds an array of `{ "name", "input", "expected" }` cases.

| File | Covers |
|---|---|
| `layout.json` | `cropFraction`, `fillScale`, `presentation`, `matRect`. Include portrait, landscape, too-small, flush, large margin, insets, and the 0.80 width cap. |
| `color.json` | sRGB hex ↔ OKLab/OKLCH round trips; `autoMat` for dark, light and saturated edges; neutral and custom mats |
| `palette.json` | `edgeColor` and `accent` on small synthetic pixel grids, given as hex arrays. Don't use decoded images: resampling differs across platforms. |
| `schedule.json` | `dueDate`, `isChangeDue` and `nextTime` with an explicit IANA time zone. Include the 31 Jan + 1 month case, a DST change in `Europe/London`, `notBefore`, and paused. |
| `backoff.json` | `RetryBackoff.delay` for 0–8 failures |
| `health.json` | Status for sequences of success and failure events with latencies |
| `text.json` | `plain`, `splitArtist`, `years`, `ArtistDetails`, `csvField` |
| `settings.json` | Raw `settings.json` documents (legacy `alwaysUseMat`, empty `objectTypes`, `resumeFrequency: never`, unknown keys, garbage values) and the settings they decode to |
| `cache.json` | File-signature sniffing (hex prefixes) and cache base names |
| `picker.json` | `candidateOrder` filtering: which sources are eligible for a request. Exclude the shuffle; test the preferred-first rule separately. |

Floating-point expectations carry a tolerance field (`"tolerance": 1e-6` for maths, and an exact match for rounded pixel rects and hex strings).

- **C# side:** a test class per file that loads the vectors (the test project links `../../SalonCoreTests/Fixtures/**` as content).
- **Swift side:** add `SalonCoreTests/VectorTests.swift`. The `Fixtures` folder is already a folder resource in `project.yml`, so the vectors are bundled with no project change. Use the existing `Fixtures` helper in `SalonCoreTests/Support/`.
- **Where expected values come from:** compute them from the Swift reference by reading the code carefully. The macOS CI job (below) then proves the Swift code agrees. If it disagrees, the Swift code wins: fix the vector, then fix C#.

The API-response fixtures (`aic_search.json`, `met_object.json`, …) drive the C# source-adapter tests too. Mirror `SourceAdapterTests.swift` and `ArtworkPickerTests.swift` case for case, and port `FixtureHygieneTests` too (no keys or personal paths in fixtures).

## CI workflows

### `.github/workflows/windows.yml`

**Triggers:**
- push and pull_request on `main` and on the port branch, for changes to `windows/**`, `SalonCoreTests/Fixtures/**`, `docs/behaviour.md` or the workflow file itself
- `workflow_dispatch`
- tags matching `win-v*`

**Jobs:**

1. **`core-tests`** (ubuntu-latest): `dotnet test windows/tests/Salon.Core.Tests`. This is the fast feedback loop.
2. **`package`** (windows-latest), which needs `core-tests`:
   - `dotnet test` again on Windows.
   - Generate a **throwaway test certificate** for this run with `New-SelfSignedCertificate`: subject `CN=Salon Test`, code-signing EKU, exported to a temp PFX with a random password. **It must never be committed or uploaded, except for the public `.cer`.**
   - Build the MSIX for **x64 and arm64** with the manifest `Publisher="CN=Salon Test"`, signed with that PFX.
   - Assemble `Salon-Windows-<version>-<shortsha>/` containing:
     - `Salon_x64.msix` and `Salon_arm64.msix`
     - `SalonTest.cer`
     - `Install.cmd`, a double-click wrapper that self-elevates and runs `install.ps1` with `-ExecutionPolicy Bypass`
     - `install.ps1`, which:
       - removes any older `CN=Salon Test` certificates from `LocalMachine\TrustedPeople` and imports this one
       - picks the MSIX matching `$env:PROCESSOR_ARCHITECTURE` and runs `Add-AppxPackage` on it (an upgrade keeps the user's data, because the publisher name is unchanged)
       - launches Salon
     - `Uninstall.cmd`, which runs `Remove-AppxPackage` and removes the test certificate
     - `README.txt` with the three-line install instructions
   - Upload that folder as the run's artifact (`actions/upload-artifact`, 30-day retention).
   - On a `win-v*` tag, also create a **pre-release** GitHub Release with the zipped folder attached.

The per-run certificate means **no repository secrets are needed**: the whole pipeline works from a fresh clone. The cost is that each install re-trusts a new test certificate, which `Install.cmd` does automatically.

The version comes from `windows/Directory.Build.props` (`Version` → MSIX `Version` as `X.Y.Z.0`), with the run number as the build part for CI builds.

### `.github/workflows/mac.yml`

**Triggers:** push and pull_request on `main` and the port branch, for changes to `Salon/**`, `SalonCore/**`, `SalonCoreTests/**`, `project.yml`, `Config/**` or the workflow file.

**Job** (macos-latest): `brew install xcodegen`, then `make test`. This is what proves the shared vectors hold on the Swift side.

The repository is public, so standard GitHub-hosted runners cost nothing.

## Phases

Work in this order. Each phase ends green before the next starts.

1. **Scaffold.** Create the `windows/` solution, `global.json`, `Directory.Build.props`, the three projects, and the additions to `.gitignore` (`bin/`, `obj/`, `.vs/`, `*.user`, `AppPackages/`, `*.pfx`, `*.cer`, `BundleArtifacts/`). Extend the gitleaks rules with a Windows personal-path rule (`C:\Users\<name>\`). Write `windows/README.md`. Exit: `dotnet build` of Core and Tests passes on Linux.
2. **Core logic** (Linux): models, text helpers, settings and JSON (with byte-compatible field names), the schedule, backoff, health, history and export, the image cache, the catalog cache, palette and colour maths, layout, and the renderer. Exit: vector tests pass and renderer tests pass. The renderer tests check pixels: mat colour at the corners, the image inside `matRect`, darker pixels just below the rect (the shadow), and full-bleed covering the canvas.
3. **Sources and picker** (Linux): all six adapters, Wikipedia links and summary, and the picker, all against the shared fixtures. Exit: the C# equivalents of `SourceAdapterTests`, `ArtworkPickerTests` and `WikipediaLinksTests` pass. Network is never touched in tests.
4. **Swift vector tests and the macOS workflow.** Add `VectorTests.swift` and `mac.yml`, push, and watch the run. Exit: macOS CI green. Any disagreement is resolved in favour of Swift.
5. **Windows app shell:** `AppModel` (a port of `AppModel.swift`, the single source of truth), the tray, the card in all four states, the Collection window, all five Settings panes, the wallpaper service, the scheduler, the hotkey, startup, notifications, theme tokens, fonts and icons. This can't be run in the Linux container, so: build it in CI, read the build output, and fix until the Windows job is green.
6. **Packaging and CI** (done by a dedicated subagent; see below). Exit: a green `windows.yml` run on the port branch, with the artifact present.
   - **Stretch:** run `Salon.exe --screenshots` on the Windows runner and upload the PNGs as a second artifact, so the UI can be reviewed before installing. Cap this at a reasonable effort. If the runner can't render WinUI headless, drop it and say so.
7. **Docs.** Update `README.md` with a short "Windows" section (download from the latest run or Release, `Install.cmd`, requirements) and a note that both apps implement `docs/behaviour.md`. Fix any drift found in `docs/behaviour.md`.

## Using subagents

The run is meant to happen in one go, in the background. The lead agent owns the plan, the integration and every commit. Subagents take well-separated pieces, and each gets the relevant section of this document plus the Swift files it ports:

- Phases 2 and 3 can be split, for example: one subagent for rendering, palette and colour; one for the sources and their tests; one for storage, settings, schedule and health. The lead merges and runs the full test suite.
- Phase 5 can split UI (card, collection, settings) from services (wallpaper, scheduler, hotkey, startup, notifications).
- **Phase 6 is one dedicated "packaging" subagent**, run at the end. It:
  1. writes `windows.yml`, `mac.yml` (if not already in place) and the scripts in `windows/packaging/`
  2. pushes, then watches the workflow runs through `gh api repos/bogdansimon/salon/actions/runs?branch=<branch>` until they finish
  3. on failure, reads the job logs (`gh api .../actions/jobs/<id>/logs`), fixes the problem, pushes again, and repeats until green
  4. reports the run URL, the artifact name and size, and the exact install steps

  If the pipeline can't be made green, it says precisely what is blocked and writes the manual steps instead (Visual Studio 2022 with the WinUI workload → open `windows/Salon.Windows.sln` → set `Salon.App` as the startup project → Package and Publish → Create App Packages → Sideloading).

## Branch and merge

- Work on a branch (`windows-port`), **not** `main`. Commit in logical steps (one per phase or sub-phase), each with a message that says what and why.
- At the end, open a **draft PR** to `main` with a summary, the CI links, what was verified and what wasn't, and the install steps.
- `main` only gets the port after it has been installed and used on a real PC for a few days.

## Done means

- [ ] `windows.yml` is green on the port branch: Core tests on Linux and on Windows, and the MSIX built for x64 and arm64
- [ ] The run has the `Salon-Windows-…` artifact with `Install.cmd`
- [ ] `mac.yml` is green: the Swift tests pass, including the new vector tests
- [ ] Every behaviour.md section has C# tests, or is listed in the PR as verified only on a real PC (tray, wallpaper, hotkey, startup, notifications)
- [ ] No secrets, certificates, personal paths or machine-specific values committed (gitleaks clean)
- [ ] README and `windows/README.md` updated
- [ ] Draft PR open with the hand-test checklist below

## Hand-test checklist (for the first days on a real PC)

- [ ] `Install.cmd` installs. Salon appears in the tray and in Start, and a work is hung within a minute.
- [ ] Every monitor gets its own native-resolution render. Check a portrait work on the mat, and a landscape one full-bleed.
- [ ] "Keep clear of the taskbar" on and off.
- [ ] Each Settings change takes effect immediately: Show, Mat colour, Margin.
- [ ] Theme change between light and dark: the neutral mat and the tray icon follow.
- [ ] Ctrl+Alt+Win+N gives a new work. Pause, Resume and the next-change line are correct.
- [ ] Put the PC to sleep across the change time: it changes on wake.
- [ ] Offline: the error card appears with a retry time, and the old wallpaper stays.
- [ ] Collection: search, Saved filter, Set as Wallpaper, Save Image As.
- [ ] Startup: after a reboot, Salon is running. Turning it off in Settings › Apps › Startup is respected.
- [ ] Virtual desktops: switch desktops and the work is on each.
- [ ] Wallpaper quality: no visible JPEG recompression. If Windows degrades it, try writing PNG instead.
- [ ] `Uninstall.cmd` removes everything.

## Keeping both apps in step afterwards

- Change behaviour in `docs/behaviour.md` and `SalonCoreTests/Fixtures/Vectors/` first, then in both codebases, in the same PR when possible.
- Both CI workflows must be green to merge.
- A new source means one Swift file plus one C# file, both tested against the same new fixture recorded by `scripts/record-fixtures.sh`.
- Releases are tagged per platform: `mac-vX.Y`, `win-vX.Y`.

## Later: the Microsoft Store (not this run)

- Partner Center account (free for individual developers), and reserve the name. "Salon" may be taken; have a fallback ready.
- Swap the manifest identity (`Name`, `Publisher`, `PublisherDisplayName`) for the Partner Center values. The Store signs the package, so no certificate is needed.
- Privacy policy URL: "no personal data collected; requests go only to the listed museum APIs and Wikimedia".
- Age-rating questionnaire: classical art includes nudity. Answer it accurately, and consider an optional "skip nudity" filter (Wikidata's depicts / genre claims can drive it).
- Store listing: screenshots, the credits, and the non-affiliation line.
