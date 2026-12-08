# Microsoft Store listing (hidden)

Salon is in the Microsoft Store only so that it runs with **Smart App Control** on: the Store signs the package with Microsoft's certificate, which Windows trusts. The listing is **hidden**. Nobody finds it by searching; it opens only from its direct link.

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
- Category: **Personalization**. Subcategory: none.
- Privacy policy: not required. Salon collects no personal information, so answer **No** to "Does this product access, collect or transmit personal information?".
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
- When Partner Center asks why the app uses the **runFullTrust** restricted capability, answer:
  > Salon is a desktop (Win32) app built with WinUI 3 and the Windows App SDK. It needs full trust to set the desktop wallpaper on every display (IDesktopWallpaper), register its global keyboard shortcut and run from the notification area.

**Store listings** (English)
- Description: the text below.
- Screenshots: at least one, 1366 × 768 or larger (PNG). Hand-taken ones from the PC are fine.
- Everything else is optional.

**Submission options**
- Publishing hold: **Publish as soon as possible** (it is hidden anyway).
- Notes for certification:
  > Salon is a notification-area (tray) app: after launch, its frame icon appears near the clock; it has no main window. Left-click the icon for the current artwork card; right-click for the menu (Settings, Collection, Next Artwork). Within a minute of the first launch it downloads a public-domain artwork from a museum open-access API and sets it as the desktop wallpaper. No account or sign-in is needed.

Then **Submit for certification**. It usually takes from a few hours to three business days. When it passes, the product page shows the Store link: open it on the other PC, select **Get**, and Salon installs and starts like any Store app, with Smart App Control on. Updates arrive through the Store after each new submission.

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
