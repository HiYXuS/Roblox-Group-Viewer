# Roblox Group Viewer

A read-only Windows dashboard for the **Roblox groups (communities) you own**. Sign in with your own `.ROBLOSECURITY` cookie and see each group's funds, revenue, games, game passes, payouts and transactions in one window.

![Overview](docs/overview.png)

> **Download:** grab `RobloxGroupViewer.exe` from the [latest release](../../releases/latest). It's a single file, so there's nothing to install and you don't need .NET.

---

## Features

**Account and groups**
- Signs in with your `.ROBLOSECURITY` cookie and shows your display name, username, user ID and Robux balance.
- Lists every group you **own**: groups where you're the owner, or hold rank 255 if the owner isn't visible. Each row has the group's icon, funds and member count.
- Totals across all owned groups: combined funds and members.

**Overview (per group)**
- Group funds, pending Robux, item sales for the last 30 days and member count.
- Number of games, players online now, total visits and favourites across all of the group's games.
- Group description and the latest shout.
- Recurring payouts: who gets what percentage.

**Revenue**
- The group's revenue summary for **Day / Week / Month / Year**. These are the same numbers as the group's Revenue page on Roblox, split by category.

**Games**
- Every game the group owns, with icon, players now, visits, favourites, likes, dislikes, rating, max players, genre, created/updated dates, and universe/place IDs.
- Double-click a game to open it on roblox.com.

**Game passes**
- All passes across the group's games, with price, whether they're for sale, and their pass IDs.

**Transactions**
- Browse group transactions by type: **Sale, AffiliateSale, GroupPayout, Purchase, PremiumPayout, AdImpressionPayout, DevEx**.
- Page through older entries with **Load more**.
- See totals and pending amounts.

**Other**
- **Export CSV** of whatever table you're looking at.
- Optional **Remember (encrypted)**: stores the cookie with Windows DPAPI, so only your Windows account can decrypt it.
- **Forget** clears the cookie from the app and from saved storage.
- Dark theme. Retries automatically when Roblox rate-limits (HTTP 429).

| Revenue | Games |
|---|---|
| ![Revenue](docs/revenue.png) | ![Games](docs/games.png) |

| Game passes | Transactions |
|---|---|
| ![Game passes](docs/passes.png) | ![Transactions](docs/transactions.png) |

*The screenshots use made-up demo data.*

---

## Security: read this

Your `.ROBLOSECURITY` cookie **is your login**. Anyone who has it can use your account. **Never paste it into a tool you don't trust**, including this one, unless you've read the source or built it yourself.

Here's what this tool does to keep it safe. You can check all of it in [`RobloxClient.cs`](RobloxClient.cs):
- It attaches the cookie **only to HTTPS requests to `roblox.com` / `*.roblox.com`**. Any other host is refused before a request is sent.
- It **only sends GET requests**, so it can't buy, sell, pay out, post, or change anything.
- It **doesn't follow redirects**, so a redirect can't carry the cookie somewhere else.
- It has no telemetry and no third-party servers. It only talks to Roblox.
- It never saves the cookie unless you tick *Remember*. If you do, the cookie is DPAPI-encrypted to your Windows user at `%APPDATA%\RobloxGroupViewer\cookie.bin`. Pressing **Forget** deletes it.

Logging out of Roblox everywhere invalidates the cookie, both in this tool and anywhere else it was used.

---

## What it can't do

- **Change anything.** It's read-only by design: no payouts, no funds transfers, no shouts, no role changes, no editing games or passes.
- **Show groups you don't own.** It lists owned groups only. Groups where you're just a member or an admin below owner are skipped.
- **Get past permissions.** Some data, such as funds, revenue, payouts and transactions, needs the matching group permissions. If Roblox refuses, the field shows **n/a** with the reason.
- **Guarantee the endpoints keep working.** It uses Roblox's web APIs, which Roblox can change at any time. It already falls back to older endpoints for games, passes and transactions where it can.
- **Show more than Roblox exposes.** Revenue periods and transaction history are limited to what Roblox's APIs return.
- **Sign you in any other way.** There's no username/password or 2-step login. You give it a cookie from a browser where you're already logged in, and an expired cookie gives *"Not authorized"*.

---

## Usage

1. Run `RobloxGroupViewer.exe`.
2. Copy your `.ROBLOSECURITY` cookie value from a browser where you're logged in to roblox.com. In your browser's developer tools, go to Application/Storage → Cookies → `https://www.roblox.com`.
3. Paste it into the box and click **Load**, or press Enter.
4. Pick a group on the left, then switch between the tabs.

Windows SmartScreen may warn the first time, because the exe isn't code-signed. Click *More info → Run anyway*, or build it yourself from source.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
git clone https://github.com/HiYXuS/Roblox-Group-Viewer.git
cd Roblox-Group-Viewer
dotnet publish -c Release -o out
```

The single-file exe ends up in `out\RobloxGroupViewer.exe`.

| File | What it does |
|---|---|
| `RobloxClient.cs` | HTTP client: Roblox-only and GET-only cookie handler, retries, all API calls |
| `Models.cs` | Data models, JSON helpers, and the DPAPI cookie store |
| `MainForm.cs` | The UI |
| `Program.cs` | Entry point |

## Disclaimer

This is an unofficial tool. It is not affiliated with or endorsed by Roblox Corporation. Use it with your own account only, and at your own risk.

## License

[MIT](LICENSE) © 2026 HazeVariX
