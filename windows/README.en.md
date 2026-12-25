# Pinpoint for Windows

Pinpoint is a screenshot annotation tool for giving UI change requests to AI: press a shortcut to capture, mark what needs to change, write your notes, and paste Markdown instructions with coordinates, colors, and nearby text straight into your AI chat or IDE.

Fully offline: no network requests, no auto-updater, no telemetry, and no crash reporting.

## Requirements

- Windows 10 version 2004 (Build 19041) or later, or Windows 11, x64
- Portable zip — no installer, no admin rights, and no .NET runtime required

## Getting Started

1. Download the Windows beta zip (its name contains `win-x64`) from [Releases](https://github.com/sherlockzang/Pinpoint/releases).
2. Extract it to any folder and run `Pinpoint.exe`.
   The app is not code-signed, so Windows may show "Windows protected your PC" the first time. Click **More info**, then **Run anyway**. Computers managed by a school or company may not offer that option.
3. Press `Alt+Q` to start capturing (customizable in Settings).
4. Press `Ctrl+Enter` (or click **Copy for AI**) to save the annotated PNG and copy Markdown instructions to the clipboard.

## Features

- Region drag selection, single-click window capture, and `Enter` full-monitor capture
- Live magnifier loupe with sRGB hex readout; press `C` to copy color
- Four tools: Pin (`1`), Box (`2`), Arrow (`3`), and irreversible pixel Mosaic (`4`)
- Drag and resize annotations; nudge with arrow keys (`Shift` + arrows for 10 px)
- Canvas zoom & pan: `Ctrl` + scroll wheel, `Ctrl` + `+` / `-` / `0`, scroll wheel to pan when zoomed (`Shift` + wheel for horizontal pan)
- Offline OCR via `Windows.Media.Ocr`, attaching nearby text automatically
- Mosaic redactions overwrite pixels directly; redacted text is stripped from Markdown and colors are sampled from redacted pixels
- Recent captures history, reopen annotations, and safe auto-cleanup (only touches Pinpoint-managed filenames or history entries)
- Badge color themes, English/Chinese bilingual UI, Light/Dark themes, start at sign-in, and optional hidden tray icon (automatically reappears if the shortcut cannot be registered)
- Drag-out PNG chip (strictly copy-only so File Explorer never moves the original file)

## Shortcuts

| Context | Shortcut | Action |
| --- | --- | --- |
| Global | `Alt+Q` (customizable) | Start capture |
| Selection | `Enter` | Capture current monitor |
| Selection | `C` | Copy sRGB hex under cursor |
| Selection | `Esc` / Right-click | Cancel |
| Canvas | `1` / `2` / `3` / `4` | Switch tool |
| Canvas | `Ctrl+Z` / `Ctrl+Shift+Z` / `Ctrl+Y` | Undo / Redo |
| Canvas | `Delete` / `Backspace` | Delete selected annotation or redaction |
| Canvas | Arrows / `Shift` + Arrows | Nudge selected annotation by 1 px / 10 px |
| Canvas | `Ctrl` + Wheel / `Ctrl` + `+` `-` `0` | Zoom / Fit to window |
| Editor | `Ctrl+Enter` | Copy for AI and save PNG |
| Text box | `Enter` / `Esc` | Finish typing and return to canvas |

## Data Locations

- Config: `%APPDATA%\Pinpoint\config.json`
- Captures & sessions: `%USERPROFILE%\.pinpoint\` (`captures\`, `sessions\`, `history.json`)

## Building from Source

Requires .NET 10 SDK on Windows:

```powershell
dotnet build windows/Pinpoint.sln -c Release
dotnet test windows/Pinpoint.sln -c Release --no-build --filter "Category!=E2E"
dotnet publish windows/Pinpoint.App/Pinpoint.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -o publish/Pinpoint
```
