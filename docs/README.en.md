# Yostar Launcher

[简体中文](../README.md) · [日本語](README.ja.md) · **English**

An **unofficial** all-in-one Windows 11 desktop launcher for the Japanese PC editions of *Arknights*, *Blue Archive*, *Stella Sora*, *Mahjong Soul*, and *Azur Promilia*. Browse official news with authentic typography, download and update game clients, manage your Japanese Yostar ID, and permanently archive your gacha history on your PC.

[Download Releases](https://github.com/AnitsuriW/YostarLauncher/releases) · [Key features](#key-features) · [Quick start](#quick-start) · [Gacha history](#gacha-history) · [Updates and backups](#updates-and-backups) · [Build from source](#build-from-source) · [License & disclaimer](#license-and-disclaimer)

> [!IMPORTANT]
> **Unofficial Third-Party Project**: Yostar Launcher is an independent, community-made **unofficial** open-source launcher. It is not affiliated with, endorsed by, authorized by, or supported by Yostar, Inc. or any game developer, publisher, or rights holder (including Hypergryph / Studio Montagne, NEXON Games, Cat Food Studio, and Manjuu). Please do not contact official customer support regarding this launcher.

![Yostar Launcher main window with the game switcher on the left and Stella Sora news and launch button on the right](images/Preview-en.png)

## Key features

- **Five-in-one JP client hub**: Switch seamlessly between Japanese PC clients in a frameless dark WPF window, read official announcements rendered in each game's signature fonts, fetch the latest official launchers automatically (`latest.yml` + SHA-512 verification + pause/resume), use game-styled action buttons with a dark install path dialog and live disk-space checks, track transfers via a hover progress card (speed, size, ETA, and marquee scrolling for long titles), and safely uninstall games or official launchers from **Settings → Game Management**.
- **Native Yostar ID management**: Embedded WebView2 is used strictly for sign-in verification (with external default-browser support for Google OAuth so you don't have to re-enter credentials), while profile inspection, device removal, and transfer code copy/reissue all run in native dark WPF dialogs.
- **Permanent local gacha archives & dark Gacha Analysis**:
  - **Arknights**: Incrementally syncs and archives pulls per UID on disk, preserving your full history well beyond the official 90-day retention window—including expired limited banners.
  - **Stella Sora & Azur Promilia**: Pure read-only Windows OCR capture (**zero simulated clicks/keystrokes, zero memory reading**), supporting live page-turn monitoring, batch screenshot drag-and-drop, and JSON import/export.
  - **Built-in Gacha Analysis**: One-click dark analytics view for all three titles—computes luck rank, average pulls per top-rarity hit, game-accurate soft/hard pity and next-pull probabilities, multi-gold 10-pulls, per-banner colored progress bars, and on-demand local avatar caching.
- **Automatic trilingual UI**: Follows your Windows display language out of the box (**English / 日本語 / 简体中文**), loads localized official Start buttons when available (*Stella Sora* ZH/EN, *Arknights* EN, *Mahjong Soul* EN, falling back to JP), prioritizes Japanese fonts for Japanese text in English UI, and supports `日本語 / English` (English UI) and `日本語 / 中文` (Chinese UI) gacha name toggling with online dictionary updates.
- **Verified self-updates**: Checks GitHub Releases, displays version diffs and Release Notes in a dark modal, verifies `SHA256SUMS.txt` before staging, and updates in place without touching your `data/`, `providers/`, or `runtime/` directories.

## Quick start

Prerequisites: **Windows 11 x64**, plus **.NET Framework 4.x**, **Microsoft Edge WebView2 Runtime**, and **PowerShell** (Windows PowerShell 5.1 or PowerShell 7), which come pre-installed on Windows 11. **Python 3** (and OpenCV/NumPy for automatic Logo detection) is optional—if missing, the launcher automatically downloads SHA-256-verified official embeddable Python 3.12 and minimal headless `opencv-python-headless`/`numpy` wheels into `runtime/python/` without modifying your system, registry, or `PATH`.

### 1. Extract and open the launcher

1. On [GitHub Releases](https://github.com/AnitsuriW/YostarLauncher/releases), download `YostarLauncher-v<version>.zip` under **Assets** and extract it into a writable folder named `YostarLauncher`.
   > If you downloaded GitHub's auto-generated `Source code` archive instead, follow [Build from source](#build-from-source).
2. Keep the bundled DLLs and subfolders in place. Double-click **Yostar Launcher.exe**. You can open it even if you have no official launchers installed. Select a game and click **Get Launcher**. Follow the installation prompts after the SHA-512 check.
3. Install the official launcher under the **same parent folder** as `YostarLauncher`. You can reuse an existing installation. Keep the official launcher folder in place, as shown below for *Arknights*.

```text
D:\YostarGames\
├── YostarLauncher\
│   └── Yostar Launcher.exe
└── Arknights_JP_Gamelauncher\
    └── Arknights_JP_Gamelauncher.exe
```

| Game | Japanese Title | Official Launcher Folder | Gacha History Method |
| --- | --- | --- | --- |
| Arknights | アークナイツ | `Arknights_JP_Gamelauncher` | Yostar ID Center sync + local permanent archive |
| Blue Archive | ブルーアーカイブ | `BlueArchive_JP_Gamelauncher` | — |
| Stella Sora | ステラソラ | `StellaSora_JP_Gamelauncher` | Read-only window OCR / screenshot import |
| Mahjong Soul | 雀魂 -じゃんたま- | `MajSoul_JP_Gamelauncher` | — |
| Azur Promilia | アズールプロミリア | `AZUPRO_JP_Gamelauncher` | Read-only window OCR / screenshot import |

### 2. Wait for setup and install the game

When Yostar Launcher detects the first installed official launcher, it automatically runs the bundled `scripts/setup.ps1 -UseBundledLauncher` to create `runtime/` and `providers/`. If no system Python 3 is detected (or only the empty Microsoft Store stub exists), a portable official Python 3.12 package is downloaded, SHA-256 verified, and unpacked into `runtime/python/` without altering your system `PATH`.

If setup files are missing, click the **GitHub link** or **Download and run** in the dialog. The launcher downloads the missing files from the revision matching your build and verifies their SHA-256 hashes before running setup. If you cancel, click **Install** to retry.

- To download a game, click **Install** and confirm the folder and free disk space. Hover over the button for speed and ETA or click to pause and resume.
- For an installed game, open the bottom-left grid menu → **Select Game Folder** and choose the folder containing both the game executable and `game-launcher-config.json`.

If you move the folders and need to rebuild the components, close the launcher, open PowerShell in `YostarLauncher` and run the following command.

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\setup.ps1 -UseBundledLauncher
```

## Yostar ID and top-ups

Click **Log In** in the upper-right corner to complete email verification and human check in the [Japanese Yostar ID Center](https://account.yostar.co.jp/). Once signed in, click your nickname → **Profile** to view your Game User ID (UID), nickname, level, server, or *Mahjong Soul* ranks for the currently selected game.

- **Google sign-in**: Clicking Google sign-in opens the official authorization flow in your **system default browser**, letting you authorize with an already signed-in Google account. Once the browser shows 「認証完了」, press `Ctrl+L` then `Ctrl+C` to copy the full URL, return to the launcher, and click **Paste from Clipboard & Sign In** (or choose **Use Built-in Window** at any time). Never share the callback URL with anyone.
- **Device & transfer code management**: Remove old signed-in devices, copy your Game User ID and transfer code, or **Reissue** a transfer code directly through native confirmation dialogs. Double-check the game title and UID before confirming—**reissuing a transfer code immediately invalidates the previous code**.
- **Sign Out**: Clears only the launcher's dedicated WebView2 session. Your local gacha archives, installed games, and external browser sessions remain untouched.
- **Top-Up Center**: Opens the official [Japanese Yostar Top-Up Center](https://payment.yostar.co.jp/) in your default browser—titles listed on the web store (**Blue Archive**, **Stella Sora**, and **Azur Promilia**) jump directly to their dedicated top-up pages, while **Arknights** and **Mahjong Soul** open the homepage. Verify the displayed account before completing any purchase.

## Gacha history

### Arknights

Open **Arknights → your nickname → Profile → Gacha History**. Page 1 appears immediately while other banners sync gently in the background and save per UID under `data/gacha/Arknights_JP/<UID>.json` (up to 10 pulls per page, displayed in Japan Standard Time, JST).

- **Permanent history beyond 90 days**: Per the [official Japanese FAQ](https://www.arknights.jp/contact-1-hint), the Yostar ID Center only retains the last **90 days** of pulls (and excludes certain banners). Open Gacha History roughly once a month and give background sync a moment to finish—archived pulls and retired limited banners remain viewable locally forever.
- **Crash-safe & merge-aware storage**: Every write maintains a `.bak` backup with automatic recovery, folds in external JSON edits without overwriting them, and backfills raw metadata (`charId / poolId / type / at`) for pulls still within the official retention window.

### Stella Sora and Azur Promilia

1. In Windows **Settings → Time & language → Language & region**, make sure the **Japanese** language pack (with Basic typing / OCR support) is installed.
2. Select the game and open **Profile → Gacha History** (saved per game UID) or, when signed out, open the bottom-left menu → **Gacha History** (saved to `local.json` for that game).
   > **Note**: Those two entry points read from separate archive files. If your history appears empty, check that you opened it from the same entry point used previously.
3. Click **Start Monitor**, open 「ガチャ履歴」 in-game (or 「提供確率 → 履歴」 in *Azur Promilia*), and **turn the pages manually**. The launcher only captures read-only window frames and never sends simulated clicks or keystrokes. A soft chime plays on each captured page, and a warning appears if a page is skipped (use the speaker icon to mute).
4. You can also click **Capture Page**, drag and drop multiple screenshots onto the panel, or use **Import JSON / Export JSON** (compatible with launcher backups and StellaDB / ssgacha files). Export a JSON backup before clicking **Clear**.

### Gacha Analysis

Click **Analysis** from the Gacha History screen of *Arknights*, *Stella Sora*, or *Azur Promilia* (available in all three UI languages) to inspect live analytics computed directly from your local archive with no extra files:

- **Summary dashboard**: Luck rank, total pulls and top-rarity rate, average/min/max pull cost, game-accurate pity & next-pull probability (*Arknights* 51+ soft pity, *Stella Sora* featured pity + 120-pull banner recruit progress, *Azur Promilia* 71/61 soft/high pity & 100% featured guarantee), plus multi-gold, 1-pull, and rarity distribution tags.
- **By-banner breakdown**: Reverse-chronological banner cards with color-coded pull bars, multi-gold highlight groups, *Stella Sora* UP / Off-banner badges, Show 5★ / Show 4★ toggle, Detailed / Compact density toggle, and on-demand cached avatars under `data/images/`. Concurrent *Stella Sora* banners keep contiguous chronological cards while accurately summing the current banner's `X/120` count across interleaved pulls (excluding older reruns >30 days earlier).

### Names and dictionaries

- The **English** interface provides a **`日本語 / English`** toggle with official English dictionaries and online updates for *Arknights* and *Stella Sora*. Because *Azur Promilia* does not yet have an official global release, unofficial community translations are excluded—the `English` toggle is automatically disabled while keeping original Japanese names.
- The **Simplified Chinese** interface provides a `日本語 / 中文` toggle across all three titles, plus online updates via **Update Table** / **Update Dict** (keeping a `.bak` backup automatically; *Azur Promilia* also syncs its portrait index dynamically).
- The **Japanese** interface always displays original Japanese names cleanly. The inline single-line summary bar above the OCR history table is shown only in Simplified Chinese, while the dedicated **Analysis** view is available in all three languages.
- Dictionary lookups for *Stella Sora* and *Azur Promilia* normalize full/half-width brackets and punctuation and resolve empty `id` entries, so older records translate and display Analysis avatars after dictionary updates without re-scanning.

| Game | Bundled Dictionary | Upstream Data Sources |
| --- | --- | --- |
| Arknights | [arknights-i18n.json](../dicts/arknights-i18n.json) | [AK-Dataknights](https://github.com/MusicOnline/AK-Dataknights) · [ArknightsGamedata](https://github.com/ArknightsAssets/ArknightsGamedata) |
| Stella Sora | [stella-i18n.json](../dicts/stella-i18n.json) | [StellaSoraData](https://github.com/Hiro420/StellaSoraData) |
| Azur Promilia | [azupro-i18n.json](../dicts/azupro-i18n.json) | [AzurPromiliaData](https://github.com/X-Zero-L/AzurPromiliaData) |

Updating dictionaries requires access to `raw.githubusercontent.com`. If offline or unmatched, entries fall back cleanly to their Japanese names.

## Updates and backups

| Component | How to Update |
| --- | --- |
| **Yostar Launcher** | Checked automatically on startup when online (displays a Release Notes modal when a newer release is available), or manually via **Settings → About → Check Updates** |
| **Selected Game** | Press `F5` or click **Check Updates** under **Settings → Game Management** |
| **Official JP Launcher** | Click **Get Launcher** under **Settings → Game Management** to fetch the latest installer from `latest.yml` (SHA-512 verified), or **Open Official Updater** once installed |

- **Safe uninstall**: **Settings → Game Management** includes **Uninstall Game** (multi-layer path safety checks + red confirmation dialog; deletes only game files while keeping gacha history, account session, and settings inside Yostar Launcher) and **Uninstall Launcher** (runs the official uninstaller and cleans up `providers/` sync components afterward without touching game files).

- **Safe self-replacement**: Pause or finish active game downloads before updating the launcher. The updater enforces an official GitHub HTTPS host whitelist, verifies the archive against `SHA256SUMS.txt`, backs up the previous executable to `work/update/backup/`, and restarts automatically while preserving `data/`, `providers/`, and `runtime/`.
- **Publisher transitions & sunsetting**: When online, the launcher syncs [`config/sunset.json`](../config/sunset.json); once a title passes its scheduled publisher transfer or service end timestamp, it is silently hidden from the sidebar on subsequent launches.
- **PC migration & backups**: Before moving to a new PC or reinstalling manually, close the launcher and back up the entire `data/` directory. Copy `data/` into the new `YostarLauncher` directory and run the setup script once to restore all preferences and gacha archives.

| Location | Contents |
| --- | --- |
| `data/settings.json` | Game installation paths, logo preferences, and launcher settings |
| `data/gacha/` | Local gacha archives and `.bak` backups for `Arknights_JP`, `StellaSora_JP`, and `AZUPRO_JP` |
| `%LOCALAPPDATA%\YostarLauncher\YostarID-JP` | Dedicated WebView2 session data for the current Windows user |

> [!CAUTION]
> Share only the official release ZIP when distributing the launcher. **Never upload or share your personal `data/` folder, `%LOCALAPPDATA%\YostarLauncher` directory, transfer codes, verification codes, Google OAuth callback URLs, or `.har` network captures containing session cookies.**

## Language and shortcuts

By default, the launcher follows your Windows display language. Pass `--lang=zh`, `--lang=ja`, or `--lang=en` (or set `YOSTAR_LANG`) to override the UI language for a session:

```powershell
& ".\Yostar Launcher.exe" --lang=en
```

| Shortcut | Action |
| --- | --- |
| `Ctrl+1` – `Ctrl+5` | Switch games by sidebar order |
| `F5` | Refresh official news/banners and check client version |
| `F8` | Toggle between game-specific news fonts and default UI fonts |
| `F11` | Toggle immersive mode (hides sidebar and chrome) |
| `Esc` | Go back, close an open panel/modal, or exit immersive mode |

<details>
<summary>Game logo detection and news typography</summary>

Under **Settings → Game Logo**, choose **Auto-detect**, **Always show logo**, or **Original artwork only** per game. To enable local OpenCV SIFT detection (which overlays a transparent PNG logo only when the background artwork lacks one in the top-left corner), run:

```powershell
python -m pip install opencv-python-headless
```

If OpenCV is absent or detection is inconclusive, Auto-detect preserves the original artwork. If an event wallpaper causes overlapping logos, select **Original artwork only** for that title.

![Comparison of category, headline, and date fonts across the five games' news panels](images/NewsPreview.png)

| Game | Category Tab | Headline | Date |
| --- | --- | --- | --- |
| Arknights | Source Han Sans JP Bold | Source Han Sans JP Medium | Bender |
| Blue Archive | Default | Noto Sans JP | Noto Sans JP |
| Stella Sora | Default | Default | Outfit Medium |
| Mahjong Soul | FOT-Greco Std | FOT-Greco Std | FTT-KswGokubutokaisho |
| Azur Promilia | Yu Gothic | Yu Gothic | Yu Gothic |

Hover over the **View All News** arrow in the top-right corner of the news card to inspect active font families. In a source build, close the launcher and run `scripts\refresh-fonts.cmd` to re-collect official web fonts.

</details>

## Build from source

1. Clone or extract this repository into a folder named `YostarLauncher`, placed alongside your official `*_JP_Gamelauncher` folders as shown in [Quick start](#quick-start).
2. Ensure the `Yu Gothic` font family and `%WINDIR%\Fonts\NotoSansJP-VF.ttf` are installed on Windows.
3. Open PowerShell in the project root, install the Python build dependencies, and run setup:

```powershell
python -m pip install fonttools brotli opencv-python-headless
powershell -ExecutionPolicy Bypass -File .\scripts\setup.ps1
```

The initial build collects official news fonts, downloads and verifies [WebView2 SDK 1.0.3179.45](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3179.45) from NuGet if needed, and outputs `Yostar Launcher.exe` in the repository root. Verify font and asset licensing terms before redistributing custom builds.

### Branching and contributing

- `main` tracks stable releases and live configuration files.
- `dev` is the active integration branch. **When submitting a Pull Request, please branch off `dev` and target `dev` as the base branch.**

<details>
<summary>Repository layout, offline tests, and release packaging</summary>

```text
YostarLauncher/
├── assets/          # Window icons, branding, and per-game launch button / transparent logo assets
├── config/          # Game definitions (games.json), social icons, operator keys, and sunset schedule (sunset.json)
├── dicts/           # Bundled JP/CN/EN name dictionaries for Arknights, Stella Sora, and Azur Promilia
├── docs/            # Translated READMEs, local user guide, and preview screenshots
├── scripts/         # Setup (setup.ps1), compiler/build scripts (build.ps1), and release packager (package.ps1)
├── src/             # C# source code (app / account / gacha) and WPF XAML views (ui)
└── tests/           # Offline mock Yostar ID Center and unit test suite
```

Run the offline mock Yostar ID Center and unit test suite (no real account required):

```powershell
.\scripts\compile.ps1 -Target "$PWD\YostarLauncher.test.exe" -TestYostarId
$test = Start-Process .\YostarLauncher.test.exe -WindowStyle Hidden -Wait -PassThru
Get-Content .\work\yostar-id-tests\result.txt
if ($test.ExitCode) { throw 'Yostar ID test failed' }
Remove-Item .\YostarLauncher.test.exe -Force
```

Run the UI self-test and build a release archive:

```powershell
.\scripts\build.ps1 -Verify
.\scripts\package.ps1
```

`package.ps1` generates `YostarLauncher-v<version>.zip` and `SHA256SUMS.txt` under `work/release/` (excluding `data/`, `providers/`, `runtime/`, and `work/`). Upload both files when publishing a GitHub Release.

</details>

## License and disclaimer

- **Open-source license**: Original source code, build scripts, and UI definitions in this repository are licensed under the **[GNU General Public License v3.0 (GPL-3.0)](../LICENSE)** (Copyright (C) 2026 AnitsuriW and contributors), with a GPL-3.0 Section 7 additional permission for linking the Microsoft Edge WebView2 SDK and Windows/.NET system libraries. Upstream repository attributions, WebView2 redistribution notices, and official game IP exclusions are detailed in **[THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)**.
- **Unofficial software**: `Yostar Launcher` is an independent, fan-made **unofficial** project created for personal desktop convenience. It is in no way affiliated with, authorized, maintained, sponsored, or endorsed by Yostar, Inc. or any of the respective game studios, publishers, or copyright holders.
- **Intellectual property**: All game titles, character names, icons, background illustrations, launch button graphics, and official fonts referenced or displayed by the launcher remain the sole property of their respective copyright and trademark owners and are **excluded from the GPL-3.0 license**.
- **Safety & scope**: This launcher does not modify, patch, or read game client binaries or process memory, does not intercept or tamper with game network traffic, and never sends simulated mouse clicks or keystrokes to game windows. Account sign-in interacts directly with official websites in an isolated local WebView2 profile or your system browser, and all settings and gacha archives are stored strictly on your local disk with zero telemetry. Use of this software is entirely at your own risk.
