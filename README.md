# ReplayViewer (tourney style)

A native **.NET 10** desktop replay viewer built directly on top of your local **osu!(lazer)** engine (`osu.Framework`, `osu.Game`, `osu.Game.Rulesets.Osu`, and `osu.Game.Rulesets.Mania`) — designed for watching and comparing `.osr` replays side-by-side in a clean broadcast / tournament-style layout.

> **Disclaimer:** ReplayViewer (tourney style) is an unofficial community tool and is **not** affiliated with, endorsed by, or sponsored by **ppy Pty Ltd**. "osu!" and "ppy" are trademarks of ppy Pty Ltd.

---

## Preview

### Gameplay — Standard 1v1
![Standard 1v1 Gameplay Preview](docs/screenshots/gameplay-std-1v1.png)

### Gameplay — Standard 2v2
![Standard 2v2 Gameplay Preview](docs/screenshots/gameplay-std-2v2.png)

### Gameplay — Standard 3v3
![Standard 3v3 Gameplay Preview](docs/screenshots/gameplay-std-3v3.png)

### Gameplay — Standard 4v4
![Standard 4v4 Gameplay Preview](docs/screenshots/gameplay-std-4v4.png)

### Match Results Screen
![Match Results Preview](docs/screenshots/match-results.png)

---

## Download & Install

Grab the latest build from **GitHub Releases** (no `.NET 10 SDK` required — only [osu!(lazer)](https://github.com/ppy/osu/releases) installed locally):

- **Installer:** `ReplayViewer-Setup-win-x64.exe` (~29.9 MB) — installs ReplayViewer with Start Menu / optional Desktop shortcut.
- **Portable:** `ReplayViewer-portable-win-x64.zip` (~38.6 MB) — extract anywhere and run `OsuReplayTourney.exe`.

---

## Features

- **Native osu!(lazer) Gameplay Engine:** Synchronized multi-replay playback using a single shared `MasterGameplayClockContainer` for audio and playfields (no web canvas simulation).
- **osu!standard Layouts:** Supports synchronized playback from **`1v1` up to `6v6`**.
- **Live Score VS Bar:** Real-time team score comparison using osu!(lazer)'s `MatchScoreDisplay` with switchable **ScoreV2 / Standardised** and **ScoreV1 / Classic**.
- **Player Avatars & osu! API v2 OAuth:** Displays player avatars in the header via **Login with osu!** (browser OAuth 2.0 using a serverless proxy — zero `client_secret` stored in the `.exe`) with local caching and automatic fallback.
- **Broadcast-Style Player Names & Miss Flash:** Bottom-right slanted **Torus Bold** player names with smooth scale-up and red flash on miss.
- **Uniform Cursor Sizes:** Automatically disables per-click cursor expansion (`CursorExpand`) and `AutoCursorSize` so every player's cursor stays identical in size across all tiles and mods.
- **Match Results Screen:** Automatically opens when the beatmap finishes (and toggleable anytime from the Control Panel), showing the winner banner, score diff, avatars, grades (`SS`–`D`), accuracy, max combo, and full judgement breakdowns.
- **Live Skin Hot-Swapping:** Ships with **owc Skin Remake** (by R1gel) as the default bundled skin, plus built-in osu!(lazer) skins (**Argon**, **Triangles**, **Classic**) and all installed skins in `<osuPath>\Skins`.
- **Multiple Replay Folders & Live Refresh:** Add extra `.osr` folders with **`+ Add Replay Folder`** / **`+ Folder`** and refresh asynchronously without restarting the app.
- **Themes, Map BG & Dim Control:** Switch between 8 color presets or any custom `#RRGGBB` hex, toggle **Use Map BG** behind the stage, and adjust **Background Dim (0%–100%)** live across both the backdrop and every playfield.
- **OBS Stream Only Mode:** Press **`F`** to hide side panels for clean broadcast capture.

---

## Requirements

- **Windows** (x64)
- **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)**
- **[osu!(lazer)](https://github.com/ppy/osu/releases)** installed locally *(binaries are loaded at runtime from `%LOCALAPPDATA%\osulazer\current` — nothing proprietary is bundled in this repo)*
- An **osu!** songs/skins/replays folder (auto-detected on first launch, or pick manually)

---

## Build from Source

Requires **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)** (and [Inno Setup 6](https://jrsoftware.org/isinfo.php) if building the installer `.exe`).

```powershell
git clone https://github.com/<your-username>/<your-repo>.git
cd <your-repo>
dotnet build OsuReplayTourney.csproj -c Release
.\launch.bat
```

To build both the portable zip and installer `.exe` into `dist\`:

```powershell
powershell -ExecutionPolicy Bypass -File .\packaging\build-release.ps1
```

On first launch, **Setup** will auto-detect your local osu! folder (`osu!.db`, `Songs`, `Skins`, `Replays`, and active skin) or let you browse manually.

If your osu!(lazer) is installed in a custom directory, set the `OSU_LAZER_DIR` environment variable to point to the folder containing `osu.Game.dll`.

---

## Keyboard Shortcuts

| Key | Action |
| --- | --- |
| `Space` | Play / Pause |
| `←` / `→` | Seek `-5s` / `+5s` |
| `F` | Toggle **OBS Stream Only** (hide/show sidebars) |
| `R` | Open **Replays & Roster** |
| `S` | Open **Skin Selector** |
| `G` | Open **Gameplay** |

Drag and drop `.osr` replay files or `.osu` beatmaps directly onto the window to load them.

---

## Optional: Hosting Your Own osu! API v2 OAuth Proxy

The desktop app uses a tiny **Cloudflare Worker** (`oauth-proxy/`) to keep `OSU_CLIENT_SECRET` off the client binary. See [oauth-proxy/README.md](oauth-proxy/README.md) for the 4-step deployment guide.

---

## License

Released under the [MIT License](LICENSE). Built using the open-source [osu!(lazer)](https://github.com/ppy/osu) & [osu!framework](https://github.com/ppy/osu-framework) ecosystem (MIT License).
