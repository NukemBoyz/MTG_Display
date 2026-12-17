# Privacy policy

*TCG GameNight, last changed 16 December 2026*

TCG GameNight keeps score for card games at your tables. It has no accounts, no ads, no analytics and no crash
reporting, and it never contacts a server on the internet. Nothing you type into it leaves your own network.

## What it keeps, and where

- **On the PC that runs it:** match titles, player names, life totals, commander damage and tournament results, in one
  file, `state.json`. With the Setup from GitHub it is in `%LOCALAPPDATA%\MTG_Display`; the version from the Microsoft
  Store keeps it in the app's own storage. Nothing else is saved.
- **On the phones that open a seat's QR code:** a random code in the browser's local storage that says which seat
  that phone holds. It contains nothing about the person or the phone. There are no cookies.

## Who can see it

The app runs a small web server on your local network so phones can show their life counter. Any device on the same
network that opens the app's address can see the scoreboard: the names and scores shown on it. Devices outside your
local network are turned away. Once a phone has taken a seat at a table, only the phones holding that table's seats,
and the PC running the app, can change it.

Player names are whatever the scorekeeper or the players type in. Use first names or nicknames if you would rather
not show full names on a screen in a public place.

## Deleting it

Reset everything in the app, or delete `state.json`. Uninstalling the Microsoft Store version deletes its storage;
uninstalling the Setup version leaves `state.json` in place so a reinstall keeps your matches. To clear a phone, clear
the site's data in its browser.

## Children

TCG GameNight does not ask for, or send anywhere, any information about the people who use it, children included.

## Questions

Open an issue at https://github.com/NukemBoyz/MTG_Display/issues. Changes to this policy are made in this file, and
its history on GitHub shows every change.
