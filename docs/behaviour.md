# Salon behaviour spec

What Salon does, independent of platform. The macOS app (`Salon/`, `SalonCore/`) and the Windows app (`windows/`) both implement this document.

**The Swift code is the reference implementation.** If this document and `SalonCore/` disagree, the code is right and this document gets fixed in the same change. Every rule below names the Swift file it comes from.

**Parity is enforced by shared tests.** Language-neutral test cases live in `SalonCoreTests/Fixtures/Vectors/*.json`, and both test suites run them. A behaviour change on one platform changes a vector file, and that fails the other platform's tests until it is ported too. Platform differences are allowed only where this document lists them (see [Platform differences](#platform-differences)).

---

## 1. Picking a work

Source: `SalonCore/Selection/ArtworkPicker.swift`, `SalonCore/Sources/ArtSource.swift`

### Candidate sources

A source can be picked if all of these hold:

- it is enabled (`settings.sourceEnabled[id]`, or the source's `enabledByDefault` when absent)
- it is not in `avoidedSources` ("Use Another Museum")
- it supports at least one of the selected object types (`painting`, `print`, `drawing`)
- it does not require an API key, or a non-empty key is stored for it (no current source needs one)

Sources whose health is **failing** are left out, unless every usable source is failing; then all usable sources are tried. The resulting list is **shuffled uniformly**. If `preferredSource` ("Try Again") is in the list, it moves to the front.

If the list is empty, the pick fails with `noMatchingWorks`.

### Trying sources

For each source in order (report "Fetching from <shortName>" to the UI), make up to **3 attempts**:

1. Ask the source for a random public-domain work matching the object types and "highlights only", excluding every id already shown or already tried in this pick.
2. Download the full image (or reuse the cached file), then check its **real** pixel size from the file header, with EXIF orientations 5–8 swapping width and height. If the source reported a size beforehand, check that first and skip the download when it fails.
3. Suitability rules:
   - long side **≥ 3000 px** (inclusive: the Art Institute serves exactly 3000)
   - long side / short side **≤ 3.0** (handscrolls and friezes are rejected)
4. Outcomes:
   - **Unsuitable image** (too small or bad shape): delete the downloaded file and try another work from the **same** source. Health is not affected.
   - **`noMatchingWorks`**: move to the next source. Health is not affected.
   - **Any other error**: record a health failure for this source, then move to the next source.
   - **Success**: record a health success. The latency measures the API call only, not the image download.

When every source has been tried, fail with `allSourcesFailed(lastError)`.

Image downloads time out after **120 s**. Every other request times out after **20 s** unless the caller sets its own timeout (Wikidata SPARQL and Wikipedia links do). Every request sends `User-Agent: Salon/1.0 (+https://github.com/bogdansimon/salon)` unless it already has one. Non-2xx responses become `http(status)`.

### Inside a source

A source makes at most **6 random draws** (`ArtworkQuery.maxDraws`) looking for an unseen, public-domain work with an image. If none qualifies, it throws `noMatchingWorks`.

Per-source request and mapping details are in the adapter files. Port them line by line, including field fallbacks and text cleanup.

| Id | File | Highlights flag | Notes |
|---|---|---|---|
| `met` | `MetSource.swift` | `isHighlight` | Search with `limit=1` at a random offset; object must be `isPublicDomain` |
| `aic` | `ArtInstituteSource.swift` | `is_boosted` | Elasticsearch-style POST; IIIF image capped at 3000 px; sends `AIC-User-Agent` |
| `cma` | `ClevelandSource.swift` | `highlight=1` | `cc0=1&has_image=1`, random `skip` |
| `rijks` | `RijksmuseumSource.swift` | none (ignored) | Linked Art API; painting ids cached for **30 days** in `Catalogs/rijksmuseum-paintings.json`, at most 200 pages |
| `smk` | `SMKSource.swift` | "has exhibition history" | Batches of 10 at a random offset; image ≤ 5120 px |
| `wikidata` | `WikidataSource.swift` | ≥ 15 sitelinks (≥ 10 for the full list) | SPARQL list cached for **7 days** in `Catalogs/wikidata-paintings.json`; Commons licence must be public domain or CC0; rendition ≤ 4096 px |

The id of an artwork is `"<source id>:<source-specific id>"`, for example `met:436535`.

### Catalog cache

Source: `SalonCore/Sources/CatalogCache.swift`

- The cached list is used while it is younger than `maxAge` and not empty.
- Otherwise it is refreshed. Concurrent callers share one in-flight refresh.
- An empty refresh result counts as `noMatchingWorks`.
- If the refresh fails, the stale list is used when there is one. Stale beats nothing.
- `warmUp()` is called in the background at launch for every enabled source.

### After the pick (enrichment)

Order matters: first links, then summary.

1. **Wikipedia links** (`WikipediaLinks.swift`, 8 s timeout). A wrong link is worse than no link.
   - If the work has a Wikidata id, the title link comes from it. The artist link comes from its creator (P170), and only when the artist is named and the creator is human.
   - Otherwise the artist must match a Wikidata person with an artist occupation whose life dates agree with the museum's. The work must then match a Wikidata item by that artist with a matching title; if several match, only the one whose year also matches counts. A matched work gains its `wikidataID`.
   - Missing artist life dates are filled from the matched artist's Wikidata dates.
2. **Wikipedia summary** (`WikipediaSummary.swift`). Only when the museum gave no description and the work has a Wikidata id: Wikidata sitelink (enwiki), then `en.wikipedia.org/api/rest_v1/page/summary/<title>`. Set `summaryCredit = "Wikipedia"` and `summaryURL`.

Enrichment failures are silent: the work is hung without links or summary.

---

## 2. Rendering the wallpaper

Source: `SalonCore/Rendering/WallpaperLayout.swift`, `WallpaperRenderer.swift`, `Palette.swift`, `SRGBColor.swift`

One work is hung on **every** display. Each display gets its own render at its **native pixel size**. Nothing but the artwork (and its mat) is ever drawn.

### Full-bleed or mat

- `cropFraction = 1 − min(imageRatio / displayRatio, displayRatio / imageRatio)`, where ratio = width / height
- `fillScale = max(displayW / imageW, displayH / imageH)`

| Show (`workFit`) | Result |
|---|---|
| `whole` | always mat |
| `auto` | mat if `cropFraction > 0.12`, otherwise as below |
| `fill` (and `auto` past the crop check) | mat if `fillScale > 1.15` (never over-enlarge), otherwise full-bleed |

**Full-bleed:** scale by `fillScale`, centre, crop the overflow.

### Mat placement

All values in pixels, with a top-left origin:

- `visibleHeight = canvasH − topInset − bottomInset`
- `height = visibleHeight × heightShare(margin)`. The shares are: `none` (stored as `"none"`) 1.0, `small` 0.84, `medium` 0.76, `large` 0.66.
- `width = height × imageRatio`
- If `width > canvasW × 0.80`: set `width = canvasW × 0.80` and `height = width / imageRatio`.
- If `width > imageW`: set `width = imageW` and `height = imageH`. Too-small sources never upscale; the margin grows instead.
- `gap = visibleHeight − height`, and `top = gap / (1 + 1.15)`. The bottom gap is 1.15 × the top gap, so the work hangs slightly above centre.
- `rect = (round((canvasW − width) / 2), round(topInset + top), round(width), round(height))`

**Shadow:** two layers under the work, both black, in points × the display's scale factor:

| Offset y | Blur | Opacity |
|---|---|---|
| 1 | 2 | 0.24 |
| 12 | 32 | 0.20 |

CoreGraphics' `blur` corresponds to a Gaussian σ of about `blur / 2`.

**Output:** JPEG at quality **0.92**, written under a **new file name every time**, because the OS caches desktop pictures by path. Older renders are deleted once the new ones are on screen.

**Rendering settings:** with `workFit = fill`, the mat options are hidden in Settings. If a work still needs the mat, it is drawn with the default mat settings (`AppSettings.forRendering`).

### Palette

Computed once per work and stored in its history entry.

- **Edge colour:** downsample the image to a long side of at most 64 px (never upscaling; each side is `max(1, trunc(side × scale))`), then average in OKLab every pixel inside the outer band of `max(1, round(min(w, h) × 0.04))` px.
- **Auto mat:** keep the edge colour's hue and set `C = min(C × 0.35, 0.035)`.
  - If `L < 0.45`, use the deep range 0.24–0.30; otherwise the light range 0.88–0.92.
  - Within the range, take the end farthest from the edge colour: the upper bound if `L` is below the range's midpoint, else the lower bound.
- **Neutral mat:** `#2B2825` when the system is dark, `#E9E4DA` when light. Re-render when the system theme changes.
- **Custom mat:** the stored colour.
- **Accent** (UI tint for the Save button and links):
  - Keep pixels with OKLCH `C ≥ 0.03` and `0.2 ≤ L ≤ 0.9`; at least 5 are needed.
  - Run k-means with k = 5 and 12 iterations, in OKLab with squared Euclidean distance. Seeds are deterministic: sort the samples by L and take index `(2i + 1) × n / (2k)`.
  - Take the largest cluster's centre and set `C = min(C, 0.08)`. Use `L = 0.45` for the light appearance and `L = 0.78` for dark.
- **Fallback palette:** edge `#8F846B`, accent light `#7A5C22`, accent dark `#D4B678`.
- **OKLab:** Björn Ottosson's matrices exactly as in `SRGBColor.swift`. Hue is in degrees, 0–360. Conversion back to sRGB is clamped to gamut. Hex output rounds `v × 255`.

---

## 3. Schedule

Source: `SalonCore/Scheduling/ChangeSchedule.swift`, `Salon/Services/Scheduler.swift`, `Salon/App/AppModel.swift`

- **Frequencies:** `daily`, `everyTwoDays`, `weekly`, `monthly`, `never` (paused). The default is `daily` at **09:00** local time.
- **Due date:** take the start of the day of the last change in the local calendar, add 1, 2 or 7 days or 1 month, then set the time of day. Months clamp, so 31 Jan + 1 month = 28 or 29 Feb. If `changeNotBefore` is set, due = `max(due, notBefore)`. There is no due date while paused. If nothing has ever been hung, the change is due at once.
- **Every change resets the count**, whether automatic, the Next button, the hotkey or Set as Wallpaper: `lastChange = now`, `changeNotBefore = nil`.
- **Editing the frequency or time never changes the work at once.** If the new schedule is already overdue, set `changeNotBefore` to the next occurrence of the time of day after now.
- **Pause and Resume:** pausing stores the previous frequency in `resumeFrequency`, and Resume restores it. `resumeFrequency` is never `never`.
- **Timer:** fire at the due instant. If that instant has already passed (a change is in flight or failed), wait for the next time of day instead of looping. When it fires, change only if still due, then schedule the next.
- **At launch and on wake from sleep:** change if due. On the very first run, always hang a work, even when paused.
- **Retry after a failed change:** wait 15 min, then 30 min, 1 h, 2 h, then every 4 h (`15 min × 2^(n−1)`, capped at 4 h). A success cancels the retry. The error card shows the minutes until the retry.
- **Display changes** (a display added or removed, or a resolution change): re-render the current work, debounced by 350 ms. Rendering-setting changes are debounced the same way.

---

## 4. Health

Source: `SalonCore/Selection/SourceHealth.swift`

Health is kept per source: `lastSuccess`, `lastAttempt`, `lastLatency` (seconds), `lastError` and `consecutiveFailures`.

| Status | Condition (checked in this order) |
|---|---|
| failing | `consecutiveFailures ≥ 3` |
| degraded | `consecutiveFailures > 0`, or `lastLatency > 8 s` |
| unknown | never succeeded |
| healthy | otherwise |

- A success resets failures and clears the error.
- A failure increments failures and keeps the previous latency when none was measured.
- Health is not shown in Settings any more. It only decides which sources the picker skips.
- Changing a source's API key resets its health.

---

## 5. History, Saved, storage

Source: `SalonCore/Storage/*.swift`

- **History entry:** `id` (UUID), `artwork`, `shownAt`, `number` ("No. 214", a running count that is never reset), `keptAt` (Saved date, or absent), `palette`.
- **Never repeat:** `shown.json` holds every artwork id ever shown, and it survives Clear History. On first load without it, use the ids in history.
- **Clear History:** keep entries that are Saved or currently on screen.
- **Image cache:** files are named `<artwork id with [^A-Za-z0-9._-] replaced by _>.<ext>`.
  - The extension comes from the file signature: `FF D8 FF` → jpg, `89 50 4E 47` → png, `II*\0` or `MM\0*` → tif, `RIFF....WEBP` → webp, `GIF8` → gif, anything else → jpg.
  - A cache hit updates the file's modified time.
  - Eviction is LRU by modified time, down to `cacheLimitMB` (default 1024). It never evicts Saved works or the work on screen.
  - Eviction runs after each change and when the limit is lowered.
- **Export Saved** works as JSON or CSV.
  - CSV columns are `title, artist, date, museum, object_url, hung_on, kept_on`. JSON rows use the keys `title, artist, date, museum, objectURL, hungOn, keptOn`, omitting absent values. Dates are ISO (`YYYY-MM-DD`, in UTC).
  - CSV follows RFC 4180: quote a field that contains a comma, quote, CR or LF, and double any inner quotes. Lines end with `\n`, including a trailing one.
- **Save Image As:** suggest the name `"<artist> – <title>.<ext>"`, with `/` and `:` replaced by `-`.

### Files

All files live in the data folder: `~/Library/Application Support/Salon/` on macOS, and the package's `LocalState` folder on Windows (see `docs/windows-port.md`).

| File | Contents |
|---|---|
| `settings.json` | `AppSettings` |
| `history.json` | `[HistoryEntry]`, oldest first |
| `shown.json` | `[String]` |
| `health.json` | `{ "<source id>": SourceHealth }` |
| `state.json` | `lastChange`, `changeNotBefore`, `shownCount`, `currentWallpaperFiles`, `currentEntryIDs` |
| `Images/`, `Wallpapers/`, `Catalogs/` | as above |

**JSON format (both platforms must read each other's files):**

- UTF-8 and pretty-printed, with keys in camelCase exactly as the Swift property names.
- Absent optionals are omitted.
- Dates are ISO 8601 in UTC without fractional seconds (`2026-12-08T09:00:00Z`).
- UUIDs are upper-case strings, and URLs are absolute strings.
- Colours are `{ "red", "green", "blue" }` with values from 0 to 1.
- `matStyle` is one of `{"auto":{}}`, `{"neutral":{}}`, or `{"custom":{"_0":{"red":…,"green":…,"blue":…}}}`.
- `nextShortcut` is `{"key":"N","keyCode":…,"modifiers":<int bitmask>}` or `null`. The bits are command 1, option 2, control 4, shift 8.
- `objectTypes` is a sorted array.

**Settings decoding is forgiving:** any missing or unreadable key falls back to its default, with one exception: a `nextShortcut` that is present but unreadable (or `null`) means no shortcut; only an absent key gives the default.

- A legacy `alwaysUseMat: true` maps to `workFit = whole`.
- An empty `objectTypes` resets to `[painting]`.
- A `resumeFrequency` of `never` resets to `daily`.
- API keys are never in `settings.json`; they go in the OS secret store.

### Settings defaults

| Setting | Default |
|---|---|
| `changeFrequency`, `resumeFrequency` | `daily` |
| `changeTime` | 09:00 |
| `notifyOnChange` | false |
| `nextShortcut` | the platform default (see below) |
| `objectTypes` | `[painting]` |
| `highlightsOnly` | true |
| `matStyle` | auto |
| `matMargin` | `none` |
| `avoidDock`, `avoidMenuBar` | true |
| `workFit` | auto |
| `sourceEnabled` | `{}` |
| `cacheLimitMB` | 1024 |

At least one source must stay enabled: the last enabled switch is disabled in Settings.

---

## 6. Text helpers

Source: `SalonCore/Support/Text.swift`, `SalonCore/Models/ArtistDetails.swift`

- **`plain(html)`:**
  - `</p><p…>` becomes a blank line, and `<br>` becomes a newline.
  - All other tags are stripped.
  - These entities are decoded: `&amp; &quot; &#39;→’ &apos;→’ &nbsp; &lt; &gt;`. Each is replaced once, in no defined order, so double-encoded text such as `&amp;lt;` may come out either way.
  - Runs of spaces and tabs collapse to one space, and the result is trimmed. An empty result becomes nil.
- **`splitArtist`:** `"Name\nDetails"` splits at the newline, and `"Name (Details)"` splits at the parentheses. Otherwise the whole string is the name.
- **`years`:** every run of 3–4 digits.
- **`ArtistDetails`** splits the museum's artist line into lifespan and nationality:

  | Input | Lifespan | Nationality |
  |---|---|---|
  | `Dutch, Zundert 1853–1890 Auvers-sur-Oise` | `1853–1890` | `Dutch` |
  | `Danish, born 1843` | `born 1843` | `Danish` |
  | `Flemish, active 1620–1650` | `active 1620–1650` | `Flemish` |
  | `Dutch, ca. 1600–1650` | `c. 1600–1650` | `Dutch` |
  | `Canadian, 1850–1920` | `1850–1920` | `Canadian` |
  | `ca. 1600–1650` | `c. 1600–1650` | none |
  | `French` | none | `French` |

  The full rules are in the file, including the `died` and `fl.` forms and the date words that are never treated as a nationality. A date word only counts as a whole word (`ca`, `ca.`, `ca 1600`), so nationalities that merely begin with the same letters (`Canadian`, `Catalan`) are kept.

---

## 7. The app (UI behaviour)

The designs in `design/*.dc.html` are the visual source of truth. The screenshots in `docs/screenshots/` show the macOS rendering of them.

### The card

The card opens from the menu-bar or tray icon. It has four states:

- **Idle**, a wall label read top to bottom:
  - the work on a plate
  - "<hung date>[ · Paused]" and "No. N"
  - the title, linked to Wikipedia when matched
  - the artist in caps, linked when matched, with the lifespan next to it and the nationality below
  - date, medium and dimensions
  - the description, cut to 5 lines with a fade and "More"; when expanded, the whole card scrolls
  - the credit ("From Wikipedia", linked)
  - the museum link
- **Loading:** "Choosing a work" changing to "Fetching from <shortName>", the next "No.", and a skeleton. The current wallpaper stays until the new image is fully ready.
- **Failed:** "<source> · not responding", "Couldn’t fetch a new work", and the buttons Try Again, Use Another Museum and Check sources in Settings…
- **Empty:** shown on first run, before anything has been hung.

The toolbar has Next, Save/Saved (tinted with the accent), Pause/Resume, Collection and Settings.

The card's height is capped to the screen. Clicking the plate opens the image full size.

### Collection window

- A gallery of history, newest first, grouped by month.
- An "All N / Saved N" switch, and a search over title, artist and museum (case-insensitive).
- An inspector for the selected work.
- An empty state, with "Browse All Works" when filtered.
- Each tile has a context menu: Open, Set as Wallpaper, Save Image As…

### Settings

- **General:**
  - Launch at login, on by default: turned on once at first launch and never forced again.
  - Changing: the frequency, the time, and a "Next change: …" line plus the wake note.
  - Notify when the painting changes (off by default; asks for permission when turned on). The notification shows the title and "artist, date".
  - Keyboard: the Next work shortcut recorder. It must include a modifier; Esc cancels and Delete clears.
- **Artwork:**
  - Selection: Paintings, Prints and Drawings, plus Highlights only.
  - Framing:
    - Show: Whole work, Auto or Fill screen.
    - Mat colour: Auto, Neutral or Custom, with a colour picker for Custom.
    - Margin: None, Small, Medium or Large.
    - Keep clear of the menu bar and Keep clear of the Dock.
  - A live preview of the current work with these settings.
- **Sources:** a switch per source and a link to the museum website. At least one source stays on.
- **Storage:**
  - Image cache: its size and count, a limit picker, Show in Finder, and Clear Cache… with confirmation.
  - History: Clear History… with confirmation.
  - Export Saved as JSON or CSV.
- **About:** the version, the tagline, credits and the non-affiliation line.

Settings take effect immediately. There is no Apply button.

---

## Platform differences

These are the only places where the macOS and Windows apps may behave differently. Anything not listed here must match.

| Topic | macOS | Windows |
|---|---|---|
| Where the UI lives | Menu-bar popover | Tray icon flyout, anchored to the tray. A right-click menu adds Next work, Pause/Resume, Collection, Settings and Quit. |
| Top inset (`avoidMenuBar`) | Menu-bar height | The toggle is hidden; the top inset is 0 unless the taskbar is docked at the top |
| Bottom inset (`avoidDock`) | Dock height, when the Dock is at the bottom | Taskbar thickness, when it is at the bottom: monitor bounds minus work area. Labelled "Keep clear of the taskbar". |
| Multiple desktops | Re-hang on every Space switch | Set per monitor with `IDesktopWallpaper`. If virtual desktops don't pick it up, re-apply on desktop switch. |
| Default shortcut | ⌃⌥⌘N (keyCode 45, modifiers 7) | Ctrl+Alt+Win+N (keyCode 0x4E, modifiers 7). `command` maps to the Win key and `option` to Alt. `keyCode` is the platform's own virtual-key code. Ctrl+Alt alone is avoided because it equals AltGr on many keyboard layouts. |
| Shortcut display | `⌃⌥⇧⌘N` | `Ctrl+Alt+Shift+Win+N` |
| API key store | Keychain, service `xyz.bogdansimon.salon.api-keys` | Credential Locker (`PasswordVault`), resource `xyz.bogdansimon.salon.api-keys` |
| Launch at login | `SMAppService` | MSIX `StartupTask` |
| Data folder | `~/Library/Application Support/Salon/` | `ApplicationData.Current.LocalFolder` |
| Wording | Finder, Mac, menu bar, Dock | File Explorer, PC, taskbar |
| Fonts | System serif (New York) and SF | Bundled Source Serif 4 (the design's own fallback, OFL) and Segoe UI Variable |
