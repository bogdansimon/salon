# Microsoft Store listing (hidden)

Salon is in the Microsoft Store only so that it runs with **Smart App Control** on: the Store signs the package with Microsoft's certificate, which Windows trusts. The listing is **hidden**. Nobody finds it by searching; it opens only from its direct link.

## Installing it

On the Windows PC, press **Windows + R**, paste this and press Enter:

```
ms-windows-store://pdp/?productid=9PHVZZFCXXQL
```

The Microsoft Store app opens on Salon Wallpaper; select **Get**. The web link (`https://apps.microsoft.com/detail/9PHVZZFCXXQL`) says *product not found*, on Windows too: the Store website does not show hidden products. Only the `ms-windows-store:` link works.

| | |
|---|---|
| Store name | Salon Wallpaper |
| Store ID | `9PHVZZFCXXQL` |
| Package/Identity/Name | `BogdanSimon.SalonWallpaper` |
| Package family name | `BogdanSimon.SalonWallpaper_86rwrhe8zdgkg` |
| Partner Center | <https://partner.microsoft.com/dashboard/products/9PHVZZFCXXQL/overview> |

## Publishing an update

1. Push to `main`. The Windows workflow's **Store package** job builds `Salon-Store-1.0.<run>.0-<sha>`; download it from the run's **Artifacts** and unzip it.
2. Partner Center › Salon Wallpaper › **Application overview** › **Update** (starts a new submission copied from the last one).
3. **Packages**: remove the old bundle, upload the new `Salon.msixbundle`, **Save**.
4. **Submit for certification**. Everything else carries over.

The repository side is automatic. Once `windows/packaging/store-identity.json` holds the Partner Center identity, every Windows CI run also builds an artifact named `Salon-Store-<version>-<sha>` containing `Salon.msixbundle` (x64 + ARM64, unsigned; the Store signs it). The version is `1.0.<run number>.0`, so each run is higher than the last, as the Store requires.

## One-time setup

1. Create a developer account at <https://storedeveloper.microsoft.com> (individual accounts are free).
2. In [Partner Center](https://partner.microsoft.com/dashboard/apps-and-games/overview): **Apps and games › New product › MSIX or PWA app**, and reserve a name (for example *Salon Wallpaper*, since plain *Salon* is probably taken).
3. Open the product, then **Product management › Product identity**. Copy these into `windows/packaging/store-identity.json` and push:

   | Partner Center | store-identity.json |
   |---|---|
   | Package/Identity/Name | `name` |
   | Package/Identity/Publisher (starts with `CN=`) | `publisher` |
   | Package/Properties/PublisherDisplayName | `publisherDisplayName` |
   | The name you reserved | `displayName` |

   These values are public: every Store package carries them.

## Submission answers

Start a submission from the product's overview page.

**Pricing and availability**
- Markets: leave them all, or pick your own country.
- Discoverability: **Make this product available but not discoverable in the Store** › **Direct link only**. (For a stricter limit, choose *Private audience* instead and add the Microsoft account emails of the people who may install it.)
- Pricing: **Free**.

**Properties**
- Category: **Personalization** › **Wallpaper + lock screens**.
- Privacy policy: Partner Center requires one because the package declares `internetClient`; answering **No** to "personal information" is reset to **Yes** on save. Choose **Provide privacy policy text** and paste the policy below.
- Product declarations: leave the defaults.
- System requirements: leave them blank.

**Age ratings** (the IARC questionnaire)
- Category: **Utility, productivity, communication or other**.
- User-generated or unmoderated content: **No**. Salon shows only works from museum collections.
- Nudity: Salon shows public-domain paintings and sculpture from museum collections, some of which include **nudity in a classical-art context**. Answer the nudity question with that, so the rating matches what can appear. Expect a rating of around 12+ / PEGI 12.
- Purchases, location sharing, chat: **No**.

**Packages**
- Upload `Salon.msixbundle` from the latest `Salon-Store-…` artifact (unzip the artifact first).
- Device families: **Windows 10/11 Desktop** only.

**Store listings** (English)
- Description: the text below.
- Screenshots: at least one, 1366 × 768 or larger (PNG). Submission 1 used `docs/screenshots/wallpaper-mat.jpg` converted to PNG (1600 × 1039), since the app could not yet run on Windows with Smart App Control on.
- Everything else is optional.

**Submission options**
- Publishing hold: **Publish as soon as possible** (it is hidden anyway).
- **Restricted capabilities** (this section stays *Incomplete* until it is filled in): why runFullTrust:
  > Salon is a desktop (Win32) app built with WinUI 3 and the Windows App SDK; Visual Studio and the Windows App SDK templates declare runFullTrust for every packaged desktop app. Salon needs it to set the desktop wallpaper on every display (IDesktopWallpaper), register its global keyboard shortcut and run from the notification area (tray icon).
- Notes for certification are no longer on this page: they go in **Supplemental info › Additional Testing Information** (left menu):
  > Salon is a notification-area (tray) app: after launch, its frame icon appears near the clock; it has no main window. Left-click the icon for the current artwork card; right-click for the menu (Settings, Collection, Next Artwork). Within a minute of the first launch it downloads a public-domain artwork from a museum open-access API and sets it as the desktop wallpaper. No account or sign-in is needed.

Then **Submit for certification**. It usually takes from a few hours to three business days. When it passes, Partner Center emails "Your submission … has been successfully processed"; it can take up to two more hours to reach customers. Then install it as in [Installing it](#installing-it). Updates arrive through the Store after each new submission.

Before installing the Store version on a PC that has the test build, uninstall the test build (Settings › Apps › Salon, or `Uninstall.cmd`).

## Listing text

**Short description** (up to 100 characters)

> Your desktop as a gallery: a public-domain masterpiece from the world's museums, every day.

**Description**

> Salon turns your desktop into a gallery, hung from the world's open museum collections.
>
> Once a day (or every two days, week or month, at the time you choose), Salon sets your wallpaper to a random public-domain artwork from The Metropolitan Museum of Art, the Art Institute of Chicago, the Cleveland Museum of Art, the Rijksmuseum, SMK – the National Gallery of Denmark, and famous works from the Louvre, the Prado, the Uffizi and more through Wikidata.
>
> Nothing is drawn on the desktop except the artwork. Click the frame icon by the clock to read about the work: title, artist, date, museum and a short description, styled like a museum wall label.
>
> • Full-bleed or museum mat: when filling the screen would crop too much, the whole painting hangs on a mat coloured from its own edges.
> • Every display is rendered at its native resolution.
> • History and Saved: everything that has hung, with favourites, search and "Set as Wallpaper".
> • Next Artwork whenever you like, from the menu or a keyboard shortcut.
> • No account, no ads, no tracking.

**Keywords** (up to 7): wallpaper, art, museum, painting, desktop background, gallery, public domain

**Copyright and trademark info:** © Bogdan Simon. Artworks are in the public domain; images come from the museums' open-access programmes.

## Privacy policy

Pasted as text in Properties › Privacy policy:

> Salon Wallpaper does not collect, store or share any personal information.
>
> The app downloads public-domain artworks and their descriptions from museum open-access services (The Metropolitan Museum of Art, Art Institute of Chicago, Cleveland Museum of Art, Rijksmuseum, SMK, Wikidata, Wikimedia Commons and Wikipedia). Like any web request, these services see your IP address when the app downloads from them; the app sends them nothing else about you.
>
> Your settings, history and favourites are stored only on your PC. The app has no accounts, no ads, no analytics and no tracking.

## Log

**2026-12-08. Why the Store.** The CI test build (`Salon-Windows-1.0.0.11`, self-signed `CN=Salon Test`) installed, but Smart App Control blocked it from starting: it allows only apps signed by a CA Windows trusts, and a locally trusted certificate does not count. The options were turning Smart App Control off (it cannot be turned back on without resetting Windows), a paid code-signing certificate (Azure Trusted Signing, about $10 a month), or the Store, which signs packages for free. We chose a hidden Store listing.

**2026-12-08. Repository side.** Added `windows/packaging/build-store.ps1`, `store-identity.json` and the `store` job in `.github/workflows/windows.yml`. The script swaps the Partner Center identity and a `1.0.<run>.0` version into the manifest for one build (the Store reserves the fourth part and needs a higher version for every submission), builds unsigned x64 and ARM64 MSIX packages, checks their identity and bundles them with `makeappx` into `Salon.msixbundle`.

**2026-12-08. Partner Center.** Created a free individual developer account and reserved *Salon Wallpaper*. Filled in the identity; Windows run 12 (<https://github.com/bogdansimon/salon/actions/runs/48177382788>) built `Salon-Store-1.0.12.0-a3d482c`, which Partner Center validated. Submission 1: not discoverable (direct link only), free, Personalization › Wallpaper + lock screens, privacy policy as text, age ratings, runFullTrust justification, testing notes. Submitted for certification the same evening.

**2026-12-08 23:47 UTC. Certified and published.** Partner Center's email: "Your submission for your app Salon Wallpaper has been successfully processed".

**2026-12-09. Installed.** The web link said *product not found* on macOS and on Windows; `ms-windows-store://pdp/?productid=9PHVZZFCXXQL` from Windows + R opened the Store app, and Salon installed and ran with Smart App Control on.
