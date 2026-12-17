# Putting the app in the Microsoft Store

## Once

1. **Developer account.** Sign up at https://partner.microsoft.com/dashboard (individual account). Microsoft asks
   for identity verification; it can take a few days.
2. **Reserve the name.** Apps and games → New product → *MSIX or PWA app* → reserve **TCG GameNight**.
3. **Product identity.** Product management → Product identity shows three values:
   `Package/Identity/Name`, `Package/Identity/Publisher` and `Package/Properties/PublisherDisplayName`.

## Every release

1. Set the version in `Directory.Build.props` (the Store needs a higher version each time).
2. Build the package with the three values from Product identity and the reserved name:
   ```powershell
   ./scripts/build_msix.ps1 -IdentityName "<Name>" -Publisher "CN=<...>" -PublisherDisplayName "<...>" -DisplayName "<reserved name>"
   ```
   It writes `dist/msix/TCG_GameNight_<version>.msix`, unsigned (the Store signs it).
3. In Partner Center, start a submission:
   - **Pricing and availability:** Free; markets as you like.
   - **Properties:** as in `listing.md`.
   - **Age ratings:** the questionnaire, answered as in `listing.md`.
   - **Packages:** upload the `.msix`.
   - **Store listings → English:** the text and screenshots from `listing.md` and `store/screenshots/`.
   - **Submission options → Notes for certification:** paste the text below.
4. Submit. Certification usually takes one to three days; Partner Center explains any rejection.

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
