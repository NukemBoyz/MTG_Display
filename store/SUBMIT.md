# Putting the app in the Microsoft Store

## Once (done)

The name **TCG GameNight** is reserved under the publisher **ND Tech**. Product management → Product identity shows:

| | |
|---|---|
| Store ID | `9NF4CK8J96RC` (https://apps.microsoft.com/detail/9NF4CK8J96RC) |
| Package/Identity/Name | `NDTech.TCGGameNight` |
| Package/Identity/Publisher | `CN=61E336C2-07FA-443B-A895-705E8A172A4A` |
| Package/Properties/PublisherDisplayName | `ND Tech` |
| Package family name | `NDTech.TCGGameNight_ywg3a8za9k314` |

`scripts/build_msix.ps1` uses these as its defaults. The first submission (2.3.0) went to certification on 2026-12-16.

## Every release

1. Set the version in `Directory.Build.props` (the Store needs a higher version each time).
2. Build the package from a clean checkout of the release tag:
   ```powershell
   ./scripts/build_msix.ps1
   ```
   It writes `dist/msix/TCG_GameNight_<version>.msix`, unsigned (the Store signs it).
3. In Partner Center, start a submission (for an update: Application overview → Update, which copies the last one):
   - **Pricing and availability:** Free; markets as you like.
   - **Properties:** as in `listing.md`.
   - **Age ratings:** the questionnaire, answered as in `listing.md`.
   - **Packages:** drag the `.msix` onto the page (about 70 MB). Partner Center warns that runFullTrust is a
     restricted capability; that is expected for a desktop app and is answered under Submission options. Store listing
     languages only appear once a package is uploaded.
   - **Store listings → English:** the text and screenshots from `listing.md` and `store/screenshots/`. Leave
     *What's new* empty on a first submission; fill it in for every update.
   - **Submission options → Restricted capabilities:** the runFullTrust answer below (at most 500 characters).
   - **Additional Testing Information** (under Supplemental info) **→ Notes for certification:** paste the text below.
4. Submit. Certification usually takes one to three days; Partner Center explains any rejection.

### Why runFullTrust (Submission options, 500 characters at most)

> TCG GameNight is a Win32 desktop app (WPF, .NET 8) packaged as MSIX; runFullTrust is the standard capability for
> such apps. It shows a scoreboard on the PC and serves a small web page on the local network so players can keep
> score on their phones by scanning QR codes. It answers only devices on the PC's own local networks, installs no
> drivers or services, does not run elevated and makes no internet connections. Source:
> https://github.com/NukemBoyz/MTG_Display

### Notes for certification

> TCG GameNight is a desktop app (WPF, .NET 8) for keeping score at card-game tables. It runs as a full-trust desktop
> application (runFullTrust) because it serves a small web page on the local network: players open it on their
> phones by scanning the QR codes on the scoreboard. The package declares an inbound firewall rule for its own
> executable for this; the app answers only devices on the PC's own local networks. No account or sign-in is needed
> and the app makes no internet connections. To test: start the app; the operator window and the scoreboard window
> open. Change a life total with the buttons, or open the address shown at the top of the operator window followed
> by /match/1/player/1 in a browser on the same PC to see a phone counter.

## Before submitting

- Run the **Clean PC test** workflow (or push a branch) and check its results.
- Try a real phone on the Wi-Fi: scan a seat, change the life total, open the same seat on a second phone (it should
  only watch), free the seat in the operator window (the first phone is told, the second takes over).
- Uninstall the Setup version first on a PC where both would be installed: both use port 8080. The Store version
  picks up the matches the Setup version saved.
