# McKuro · Wuthering Waves & Punishing: Gray Raven

[简体中文](README.md) · [English](README.en.md) | [Website](https://zpc5560.github.io/McKuro/) · [Stable release](https://github.com/ZPC5560/McKuro/releases/latest) · [Changelog](CHANGELOG.md) · [Issues](https://github.com/ZPC5560/McKuro/issues)

McKuro is an unofficial, open-source desktop launcher for **Wuthering Waves** and **Punishing: Gray Raven**. Enable either game or switch between both on Home. Each game has its own installation folder, version, account view and play history.

> [Desktop v1.4.0.1](https://github.com/ZPC5560/McKuro/releases/tag/v1.4.0.1) · [Android companion 0.1.0](https://github.com/ZPC5560/McKuro/releases/download/v1.4.0.1/McKuro-Companion-0.1.0.apk) · [Agent Skill](https://github.com/ZPC5560/McKuro/releases/download/v1.4.0.1/mckuro-advisor-skill.zip)
>
> On Windows, close the old launcher and install into the folder containing `McKuro.exe`. To pair an Android device, enable LAN sync in Settings and generate a single-use code. The phone needs no KuroBBS login. LAN sync and MCP have separate switches and are both off by default. See the [pairing guide](mobile/companion.md), [Android build notes](mobile/README.md) and [Agent Skill](skills/mckuro-advisor/SKILL.md).

| Wuthering Waves | Punishing: Gray Raven |
| --- | --- |
| ![Wuthering Waves](website/assets/anna.webp) | ![Punishing: Gray Raven](website/assets/chaos.webp) |
| Waveplates, Waveplate Crystals, activity and recovery timers | Serum, daily activity, dorm commissions and weekly progress |
| Resonator builds, weapons and Echo scores | Commander profile, owned frames, build details, frame and weapon coatings |
| Tower of Adversity, Mortal Matrix, Tactical Hologram and exploration | Phantom Pain Cage, War Zone and reset timers |
| Resource tiers, minimal or full installs, patch restart notices | Update preflight, manifest-based repair and experimental side-by-side updates |

## Getting started

1. Open **Settings → Enabled Games**. Choose one game to hide the switcher or enable both to switch from Home.
2. In Launcher, link an existing installation or install the game. On Windows, McKuro can find the official launcher's install records. Check versions, pre-download updates and repair files separately for each game.
3. Select a game on Home before opening Account. The background, daily stats, news, events and challenges follow your selection. Gacha Analysis and Redeem Codes are only available for Wuthering Waves.
4. Switch games during version checks and pre-downloads. Return to the original game to review progress or resume a download. Installation, repair and resource deletion still lock the switcher.

McKuro minimizes to the taskbar when PGR starts and restores the window on exit. Choose the tray or disable minimization under Game Launch. If McKuro reports a patch write failure, use the [release installer](https://github.com/ZPC5560/McKuro/releases/tag/v1.4.0.1) in a standard application folder and check that the game can write to `PGR_Data\StreamingAssets`. Keep your existing game resources.

See the [game integration guide (Chinese)](examples/game-integration.md), [sample module](examples/NextGameModule.cs) and [multi-game UI tests](tests/McKuro.UiTests/ModuleIntegrationTests.cs).

[![Release](https://img.shields.io/github/v/release/ZPC5560/McKuro?label=Release&color=blue)](https://github.com/ZPC5560/McKuro/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/ZPC5560/McKuro/build-and-test.yml?branch=main&label=CI)](https://github.com/ZPC5560/McKuro/actions/workflows/build-and-test.yml)
![.NET](https://img.shields.io/badge/.NET-11-5C2D91) ![Avalonia](https://img.shields.io/badge/Avalonia-12.1-8B44AC) ![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey) [![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

## Requirements

- The launcher ships for Windows x64, macOS (Apple silicon and Intel) and Linux x64. Game installation and repair target Windows PC clients. macOS can launch the Mac App Store edition of Wuthering Waves and check for updates. Account, character, event and news pages are available on both macOS and Linux.
- Building from source requires the .NET 11 SDK (see [global.json](global.json)). The release packages do not require the SDK.

## Quick Start

Start in a new folder. Skip the first two commands if you already have the development branch checked out.

```bash
git clone --branch feature/game-registry-ui https://github.com/ZPC5560/McKuro.git
cd McKuro
dotnet restore                                    # restore dependencies
dotnet build McKuro.slnx -c Release               # solution builds need an explicit -c Release
dotnet run --project src/McKuro                   # run (project-level builds default to Release, see Directory.Build.props)
dotnet test McKuro.slnx -c Release                # run tests
dotnet publish src/McKuro -c Release -r win-x64 --self-contained    # AOT publish (run on Windows)
dotnet publish src/McKuro -c Release -r osx-arm64 --self-contained  # macOS local AOT check
dotnet publish src/McKuro -c Release -r linux-x64 --self-contained  # Linux local AOT/UI check
```

> **Build configuration**: project-level builds (`dotnet run --project src/McKuro`, etc.) default to Release via `Directory.Build.props`; solution-level builds (`dotnet build`/`dotnet test` without a project path) get `Debug` injected by the SDK — **always pass `-c Release` explicitly** (`McKuro.slnx` declares the `Release|AnyCPU` mapping).
>
> **AOT note**: `PublishAot` is enabled. AOT cannot cross-compile: win-x64 must be published on Windows; osx-arm64 can be verified locally on macOS.

Windows publishes include `Endpne.LibMPV.Windows` (libmpv-2.dll) conditionally per RID — no separate VLC install needed. Linux uses the system `libmpv`; when no usable media runtime is found on macOS/Linux, the launcher keeps the official static first frame without affecting other pages.

## Project Structure

```
McKuro/
├── McKuro.slnx                     # solution
├── src/McKuro/                     # Avalonia desktop app (Semi theme)
│   ├── Views/                      # Home / Launcher / Gacha / Characters / Sign-in / Events / News / Codes / Play Stats / Challenges & Exploration / Account / Settings
│   ├── ViewModels/                 # MVVM (CommunityToolkit.Mvvm)
│   ├── Controls/                   # AsyncImage / VideoBackgroundControl(libmpv) / charts / WebView2·WKWebView (CAPTCHA) / Live2DModelHost
│   ├── Services/                   # manual DI (AppServices) + system materials / game process monitor / daily scheduler / i18n / Live2D runtime lookup
│   └── Assets/lang/                # zh-Hans / en-US UI strings
├── src/McKuro.Core/                # UI-free core library (AOT-friendly, source-generated JSON)
│   ├── Services/Gacha/             # log decryption / URL extraction / endpoints / analysis / storage / cloud dual channel
│   ├── Services/Game/              # manifest loading / resumable download / diff install (hpatchz) / update / play time
│   ├── Services/Roles/             # KuroBBS API / Official Guide Site / local data / cache / Echo rating
│   ├── Services/Kuro/              # KuroBBS login / sign-in / daily tasks
│   ├── Services/CloudGame/         # Cloud Wuthering Waves SDK login / node latency / launch queue
│   ├── Services/Tower/             # Tower of Adversity / Mortal Matrix / Whimpering Wastes / Tactical Hologram / Exploration
│   ├── Services/Wiki/              # KuroBBS news front / hot topics / announcements
│   ├── Services/                   # Update (self-update) / Launcher / Notification / Redeem / Settings and the rest
│   └── Infrastructure/             # SQLite / AtomicFile atomic writes / SecretProtector encryption
├── src/ThirdParty/Sparkle.Live2DView/  # vendored Live2D rendering control (MIT)
├── tests/McKuro.Tests/             # xUnit unit tests
└── tests/McKuro.UiTests/           # Avalonia headless UI tests (real App.axaml)
```

## Usage Guide

### Account Sign-in

Select a game on Home, then open **Account → KuroBBS**. Use phone verification or select token sign-in. If already signed in, choose **Add account** first. Token sign-in needs your KuroBBS user ID (not your game UID), device ID (devCode) and token from the same session. See the [sign-in guide in Chinese](https://zpc5560.github.io/McKuro/#token-login).

One KuroBBS account can provide data for both games if both characters are linked. Cloud Wuthering Waves and the official guide site are specific to Wuthering Waves. Do not include credentials in issues, screenshots or logs.

### Gacha Analysis (Wuthering Waves only)

1. Sign in to KuroBBS or Cloud Wuthering Waves on the Account page (the local log channel is used when signed out).
2. Click **Gacha Analysis → Sync**: the Cloud API is tried first; on failure it falls back to decrypting `Client/Saved/Logs/Client.log` to extract the record URL and pulls the full history from the official endpoint; when both fail, the local SQLite cache is displayed.
3. The banner list shows per-banner stats; click a banner for 5★ details (ceiling count / whether it was on-banner).

> UP tagging depends on a third-party banner schedule source (which may be unavailable). When unavailable only pity statistics are shown; undeterminable banners such as the standard weapon banner never show UP/off-banner badges.

### Characters & Challenges

- Wuthering Waves: inspect builds using KuroBBS or the official guide site, then check individual challenge records and map progress.
- Punishing: Gray Raven: link your commander on KuroBBS. Filter owned frames by category and select a frame to load its build. Frame and weapon coatings have separate views. The challenge page shows personal progress for the current cycle.

### Server Channels

- Wuthering Waves: existing folders can be detected. Package manifests cover mainland China, Bilibili and global clients. Choose the resource tier on the launcher page.
- Punishing: Gray Raven: mainland China, Bilibili, global and Taiwan. Select the folder containing `PGR.exe` and confirm the channel. A manual version selection is for local launch, not a replacement for manifest verification.
- These are game distribution channels. Data availability depends on account linking and service support for each region.

### Live2D Model (Windows / macOS / Linux)

The Cubism Core runtime ships with the installer; character models are not bundled. Place your Cubism model folder in `live2d/` or import one from Settings.

In the **Live2D Model** block of Settings:

1. **Runtime is bundled**: three copies of Core ship in the `live2d/` folder next to the app — `Live2DCubismCore.dll` (Windows), `libLive2DCubismCore.dylib` (macOS, universal), `libLive2DCubismCore.so` (Linux); the status badge shows "ready".
2. **Import a model**: to bring your own, click "Import Model Folder" and pick a folder containing a Cubism 3+ `.model3.json` (scanned recursively), then select the model from the dropdown.
3. **Configure**: scale (0.5–3x) / horizontal / vertical position / opacity sliders; the settings preview supports drag and wheel zoom written back in real time, applied to the Home page instantly.
4. Turn on "Show Live2D model on Home"; the model overlays above the home wallpaper and below the content cards (display-only, never blocks interaction).

Verification status: **Windows x64 and macOS arm64 are verified rendering on real hardware**; macOS x64 and Linux x64 ship a bundled Core with correct symbols but have not been verified on a real machine yet. Cubism Core and model files have their own license terms — confirm your usage scope; the basis for redistribution is documented in `src/McKuro/Assets/live2d/NOTICE.txt`.

### UI Language

Settings → **UI language** supports **简体中文 / English**, applied after restart. Bilingual resources cover all page copy, messages and service-layer statuses (the `CoreStrings` gateway: Core resolves strings through a parser registered by the app, falling back to the original Chinese in unit tests when none is registered).

## Releases & Installer

Release tags (`v*`) trigger GitHub Actions to build Native AOT binaries for all platforms and attach them to the Release:

| Asset | Platform | Notes |
| --- | --- | --- |
| `McKuro-setup-<ver>.exe` / `McKuro-win-x64-<ver>.zip` | Windows | Installer compiled from `installer/setup.iss` (Inno Setup): Chinese/English wizard, desktop shortcut, uninstaller |
| `McKuro-osx-arm64-<ver>.dmg` / `McKuro-osx-x64-<ver>.dmg` | macOS | arm64 pack bundles libmpv — video works out of the box; unsigned, first launch: right-click → Open |
| `mckuro_<ver>_amd64.deb` / `mckuro-<ver>-1.x86_64.rpm` | Linux | Video requires the system libmpv, falling back to the static cover when missing |

For unpacked assets run `chmod +x McKuro` first. To compile the installer locally (requires Inno Setup 6):

```bash
ISCC.exe /DMyAppVersion=1.4.0.1 installer\setup.iss
```

## Self-Update

Settings checks GitHub Releases (default repository `ZPC5560/McKuro`); the update pipeline follows [Haiyu](https://github.com/HaiyuGame/Haiyu)'s design:

- **Check fallback**: GitHub API → GitHub HTML degradation — updates still work when the anonymous API quota is exhausted or `api.github.com` is unreachable; Release results are cached for 5 minutes (auto + manual checks don't double-spend the quota).
- **Download**: resumable (`.part` + Range, auto-retry on stalls); when a digest is available (the sha256 GitHub computes for every release asset — the text you can copy on the release page; the release body also works), **sha256 integrity verification** runs after download and mismatches trigger a discard-and-redownload; without a digest the update is not blocked, and Settings honestly reports whether verification was active.
- **Optional acceleration**: download acceleration template (supports the `{downloadUrl}` placeholder, e.g. `https://gh-proxy.example/{downloadUrl}`); GitHub IP SNI-fronting (off by default, effective immediately, bypasses DNS pollution via a built-in IP table, each IP times out independently after 5 s before the next is tried).
- **Install**: the zip green pack is preferred (unzip in place, then restart); the exe installer runs silently (`/VERYSILENT` + `/DIR` pinned to the current directory, `/CURRENTUSER` without UAC when the directory is writable, a watcher script relaunches the new version), zero wizards throughout.
- **Auto-check**: a silent check runs 5 s after launch (on by default); a new version can auto-download, install and restart (zero clicks, off by default) or ask via dialog (update now / later / skip this version). Double-clicking setup.exe manually locates an existing install (the app self-registers `HKCU\Software\McKuro\InstallPath`, covering zip portable installs without uninstall registry entries).

## Testing & CI

- `tests/McKuro.Tests`: xUnit unit tests (log decryption, gacha analysis, banner statistics, update pipeline, notifications, i18n, and more).
- `tests/McKuro.UiTests`: Avalonia headless UI tests that load the real `App.axaml` resources and styles, smoke-testing the startup wiring end to end.
- `build-and-test.yml`: build + test on a Linux + Windows matrix for every push/PR; release tags or manual dispatch run the full-platform AOT publishes and attach Release assets.
- `website.yml`: rebuilds and deploys the website on main or master when website inputs change, failing on any drift between built output and committed artifacts.

## Logs

Runtime logs are written to the log directory (**Windows: `<exe dir>\logs`; macOS/Linux: `%AppData%\McKuro\logs`**), organized by category (`SmsLogin`/`GeetVerifyService`/`GameUpdater`, …) with per-date files (`McKuro-yyyyMMdd.log`); a new file starts automatically at day change and old files are kept. Coverage includes CAPTCHA verification, SMS send responses, updates and downloads — the Settings page "Open Log Directory" button jumps straight to the root.

## Website

Project website (GitHub Pages, currently Chinese-only): <https://zpc5560.github.io/McKuro/>

- `website/` holds the committed build output (directly browsable); `website-src/` holds the maintainable sources.
- Sources are split by role: `website-src/html/`, `css/`, `js/`, with HTML and CSS concatenated in filename order. The website and [30-second preview](website/assets/mckuro-intro.mp4) use AI-assisted fan art stored in `website/assets/`. Only McKuro branding is copied from the client. Icons live in `website-src/src/icons/` (Phosphor, MIT), font sources in `website-src/font-src/`.
- Rebuild:

  ```bash
  pip install fonttools brotli
  python website-src/build.py
  python -m http.server 8000 --bind 127.0.0.1 --directory website
  ```

  The build subsets the CJK font down to the glyphs actually used (~3.4 MB → ~220 KB) and inlines all icons into an SVG sprite. The pages request no CDN.

- `.github/workflows/website.yml` compares build output with committed artifacts and fails on any mismatch, so the live site can never run a stale copy.

> UI screenshots on the website are **web redraws** using sample data — they contain no real account information.

## Privacy & Data

- Settings and local history are stored on your device: `%AppData%/McKuro` (Windows) or `~/.local/share/McKuro` (macOS/Linux).
- Login, sync and check-in contact the relevant services. Gacha history and character data are cached and displayed locally.

## License

- McKuro source code is licensed under the **[MIT License](LICENSE)** (Copyright © 2026 ZPC5560).
- Third-party assets keep their original licenses and are not covered by MIT:
  - The legacy Shorekeeper icon (`shorekeeper_icon.png`) is official artwork shared under **CC BY-NC-SA** — non-commercial use only.
  - [Sparkle.Live2DView](https://github.com/Mozi216/Sparkle.Live2DView) and [Live2DCSharpSDK](https://github.com/Coloryr/Live2DCSharpSDK) are **MIT**; `Live2DCubismCore.dll` / `libLive2DCubismCore.dylib` / `libLive2DCubismCore.so` are under the **Live2D Proprietary Software License Agreement**, whose `RedistributableFiles.txt` permits redistribution with the application — which is the basis for bundling them; see `src/McKuro/Assets/live2d/NOTICE.txt` for the full notice.
  - Website icons (Phosphor) are **MIT**; the bundled `hpatchz` component follows its upstream license (`Assets/HpatchzResource/LICENSE.txt`).
- The names Wuthering Waves and Punishing: Gray Raven, game data endpoints and related content belong to Kuro Games / KuroBBS and their respective rights holders; this project is unaffiliated (see [Disclaimer](#disclaimer)).

## Disclaimer

McKuro is a community-driven open-source project, unaffiliated with and not endorsed by Kuro Games or the KuroBBS team. Game names, icons and data-endpoint rights belong to their respective owners. This project exists for local data display and gameplay convenience only.

## Special Thanks

Some features and implementations reference these open-source projects — many thanks:

- [Haiyu](https://github.com/HaiyuGame/Haiyu) — gacha analysis algorithm (pity / miss rate / luck score), banner UP schedules, launcher interactions (process monitoring / minimize placement / post-game window state), update-channel fallback design
- [WutheringWavesTool](https://github.com/leck995/WutheringWavesTool) — log decryption, gacha endpoints, local data parsing, Tower of Adversity / Mortal Matrix / Wastes parsing
- [Sparkle.Live2DView](https://github.com/Mozi216/Sparkle.Live2DView) — Live2D rendering control for the Home page (Avalonia OpenGL, MIT), built on [Live2DCSharpSDK](https://github.com/Coloryr/Live2DCSharpSDK) (C# Cubism SDK, MIT)
