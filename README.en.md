# Codex Chinese Launcher

A lightweight external launcher that starts **Codex Desktop for Windows** in Simplified Chinese with one double-click. It does not modify the Codex installation.

> **v1.1.3** fixes Chinese localization failing when a proxy / VPN is active. This release is based on the localization engine of [shibaweidu/codex-desktop-zh](https://github.com/shibaweidu/codex-desktop-zh) v0.8.3 (MIT License); the original copyright notice is retained and changes are documented below.

## Download

Get the files from [GitHub Releases](https://github.com/astravyan/codex-zh-launcher/releases/latest):

| File | Description |
|---|---|
| `Codex-Zh-OneClick.exe` | One-click launcher (Windows 10/11 x64) |
| `codex-zh-launcher-1.1.3-source.zip` | Complete source code matching tag `v1.1.3` |

SHA-256 checksums are listed in the release notes. This release ships the Windows one-click launcher only; it does not publish the old `Codex-Zh-Launcher-Min-x64.exe`, the five-page workbench, or macOS builds.

## What it does

- Starts Codex directly in **Simplified Chinese**; no window in the normal case, no background tray process.
- Detects and repairs the **proxy/VPN-related localization failure**: some networks make the Statsig dynamic config `72216192.enable_i18n` false or missing. Before page scripts run, the launcher seeds `__STATSIG__` and wraps the Statsig client to force this gate to `true`; running sessions are patched in place too.
- Prefers localizing an already-running Codex in place. When a restart is genuinely needed for a session opened outside this launcher, it waits up to 25 seconds and asks once.
- Uses a tray balloon for “repaired automatically”; modal dialogs are reserved for closing someone else's active session or final failure.
- Never edits `app.asar` or the Codex installation and collects no data.

## Usage

1. Make sure Codex Desktop is installed on Windows.
2. Double-click `Codex-Zh-OneClick.exe`.
3. Double-click it again on later runs. Normally no window appears.

Useful switches: `--check`, `--no-dialogs --verbose`, `--exe <path>` (portable Codex), `--auto-restart` / `--ask`, `--test-notice`, `--explain-repair "<detail>"`.

See [docs/ONECLICK.md](docs/ONECLICK.md) and [docs/I18N-GATE.md](docs/I18N-GATE.md) for details (Chinese).

## Changes in v1.1.3

- Fixed Chinese localization with an international network/proxy by forcing the Statsig i18n gate before page scripts run and patching running clients.
- Verification now distinguishes “not rendered yet” from “wrong language” and polls instead of treating a blank page as English.
- Reduced false popups: waits for exiting processes, retries attach three times, records its own session, and asks only for another launcher's active session.
- Unified the version as 1.1.3 and pointed repository, update-check and feedback links at `astravyan/codex-zh-launcher`.

## Build from source

Only the .NET Framework compiler bundled with Windows is required:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File launcher/build-launcher.ps1
# output: dist\Codex-Zh-OneClick.exe
node tests/i18n-gate.test.cjs
```

The upstream five-page workbench sources (`build.ps1`) and macOS sources remain in the repository for reference, but this repository's releases do not publish them and macOS was not re-verified locally.

## Logs

`%LOCALAPPDATA%\CodexZhLauncher\logs\launcher.log` (also printed by `--check`).

## Credits and license

The localization engine and engineering base of v1.1.3 come from [shibaweidu/codex-desktop-zh](https://github.com/shibaweidu/codex-desktop-zh) v0.8.3 under the MIT License. This version adds the i18n gate fix, detection improvements and the one-click launcher, and updates version numbers and repository links. Historical v0.8.x release/acceptance documents under `docs/` describe the upstream baseline.

This is an unofficial third-party tool, not affiliated with OpenAI or Microsoft. Licensed under the [MIT License](LICENSE).
