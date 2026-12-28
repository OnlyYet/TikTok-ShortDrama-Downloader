# ShortDrama Downloader (`ShortDramaCN`)

<p align="center">
  <a href="README.md">简体中文</a> | <strong>English</strong>
</p>

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?logo=windows)
![Framework](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4?logo=dotnet)
![Version](https://img.shields.io/badge/Version-1.0.3-brightgreen)
![License](https://img.shields.io/badge/License-GPL--3.0-blue)

A Windows desktop TikTok short-drama browser, parser, downloader, and local media library manager built with **.NET 8 + WPF**. Supports **Simplified Chinese and English** UI switching (auto-detects OS language or switches instantly in Settings), built-in WebView2 sign-in, multi-threaded concurrent download queues, automatic cover/synopsis/metadata archiving, and FFmpeg-powered local video merging & H.264 transcoding.

---

## ✨ Features

### 1. Discover & Search
- **Multi-Shelf Browsing**: Browse All, Popular, New, and Updated shelves across 15 regions with dynamic server filters and infinite scrolling.
- **Fast Search**: Press `Enter` to search in a dedicated results view; return seamlessly to your previous shelf snapshot and scroll position.
- **Batch Actions**: Click posters for episode details, hover for one-click full-series download, multi-select with checkboxes / `Ctrl`, or batch-download a specified number of dramas (1–500) in order.

### 2. Parse & Batch Download
- **Flexible Input**: Search by drama title or paste TikTok drama links, single video links, short links, creator profiles, or mixed IDs (`Enter` to parse, `Shift+Enter` for a new line).
- **Granular Options**: Select all / clear / range-select episodes, choose `1080p` / `720p` / `540p` quality, `HEVC` / `H.264` codec, embedded multi-language subtitles, and Episode 1 quick preview.

### 3. Download Queue & Archiving
- **Grouped Concurrency**: Track progress grouped by drama with configurable concurrent dramas and episodes per drama (up to 16 total concurrent downloads).
- **Safe Resume**: Gracefully stops active processes on exit and saves unfinished jobs; on restart, prompts whether to **Resume All** or **Discard** instead of auto-starting silently.
- **Automatic Archiving**: Saves cover art (`cover.jpg`/`png`/`webp`), UTF-8 synopsis (`简介.txt`), and `_tokdrama.json` metadata in each drama folder.
- **Diagnostic Logs**: Automatically removes `.download.log` after successful downloads while preserving logs for failed, paused, or canceled jobs.

### 4. Local Media Library
- **Scan & Sort**: Sort local dramas by newest, oldest, views, episode count, or name, with completeness and disk usage stats.
- **Post-Processing**: Merge episodes into a single MP4, transcode compatible H.264 copies, merge H.264 copies, repair missing/incomplete episodes (with automatic backup), preview built-in, or move to Recycle Bin.

### 5. Account, Appearance & Bilingual UI
- **WebView2 Sign-In**: Built-in TikTok sign-in window exporting Netscape cookies for `yt-dlp`, supporting account switching and external cookie import.
- **Instant Theme & Language Switching**: Switch between **Dark / Light** themes and **简体中文 / English** in Settings with instant live updates.

---

## 📦 Download & Installation

### Requirements
- **OS**: Windows 10 / Windows 11 (64-bit x64)
- **Runtime**: The installer bundles `.NET 8 Desktop Runtime`, `yt-dlp`, and `FFmpeg`. If Microsoft Edge WebView2 Runtime is missing, the installer automatically downloads it from Microsoft.

### Get the Installer
1. Go to the [Releases](https://github.com/OnlyYet/TikTok-ShortDrama-Downloader/releases) page and download `ShortDramaCN-Setup-1.0.3-x64.exe`.
2. Run the setup wizard to install (includes Start Menu shortcut, optional Desktop icon, and standard uninstaller).

> **Note**: The installer is currently unsigned, so Windows SmartScreen may show an "Unknown publisher" prompt. Verify it is from the official Releases page and choose **Run anyway**.

---

## 🛠️ Build & Package Locally (Windows)

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (only required for building the `.exe` installer, with `ChineseSimplified.isl`)

### Commands

```powershell
# 1. Run in development mode
dotnet run --project .\ShortDramaCN.csproj

# 2. Download verified tools (yt-dlp / FFmpeg) and publish self-contained output
.\publish-release.ps1

# 3. Build Windows installer (outputs artifacts/ShortDramaCN-Setup-1.0.3-x64.exe & SHA256SUMS.txt)
.\package-release.ps1
```

### Offline Integration Checks

```powershell
dotnet run --project .\checks\DownloadLogChecks.csproj --configuration Release
```

---

## 📁 User Data Location

Settings, cookies, WebView2 profile data, and download queue state are stored in:

```text
%LOCALAPPDATA%\ShortDramaCN
```

Uninstalling the app does **not** remove this folder or your downloaded videos.

---

## 📜 Third-Party Components & License

This project uses the following third-party components under their respective licenses (see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and [licenses/](licenses/)):

- **FFmpeg** (external process, GPL-3.0)
- **yt-dlp** (external process, Unlicense)
- **Microsoft Edge WebView2 SDK**
- **.NET 8 / WPF** (MIT)

This project is licensed under the **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)**.

---

## 💬 Feedback & Community

- Bug reports & feature requests: [GitHub Issues](https://github.com/OnlyYet/TikTok-ShortDrama-Downloader/issues)
- Chinese user QQ Group: `1084163432` (see [README.md](README.md) for QR code)

---

## ☕ Support / Buy Me a Coffee

This project is completely free and open-source. If it saves you time, voluntary crypto donations are warmly appreciated!

| Coin | Network | Address |
| :--- | :--- | :--- |
| **USDT** | **BNB Smart Chain (BEP-20)** | `0x4464055e6e6317fec6c301dea7376a8cfc285bd9` |

<p align="center">
  <img src="docs/images/usdt-bep20.jpg" alt="USDT BEP-20 Donation QR Code" width="240"/>
</p>

> **Note**: Please make sure to select the **BNB Smart Chain (BEP-20)** network when sending USDT. Do not send NFTs to this address.

---

## ⚠️ Disclaimer

- This project is intended strictly for personal learning, technical research, and local media management.
- Please comply with the target platform's Terms of Service and all applicable copyright laws in your jurisdiction. **Do not use this tool for copyright infringement or commercial redistribution.**
- The author assumes no responsibility for any legal consequences resulting from the use of this software.
