<img src="docs/images/icon.png" width="96" alt="Pinpoint icon">

# Pinpoint

[简体中文](README.md) | English

A macOS screenshot annotation tool for giving feedback to AI. Take a screenshot, mark what should change, and press `⌘↩`. Your clipboard then holds Markdown instructions with coordinates, colors and nearby text, ready to paste into Claude, Cursor or Antigravity.

![Annotation window](docs/images/editor-en.png)

## How to use it

1. Press `⌥A` to capture. You can change the shortcut in Settings.
2. Drag to select an area, or click to capture a whole window.
3. Add annotations and write what should change.
4. Press `⌘↩` (Copy for AI) and paste into your chat.

![Selecting an area](docs/images/capture-en.png)

### While capturing

| Input | Action |
| --- | --- |
| Drag | Select an area |
| Click | Capture the window under the pointer |
| `↩` | Capture the whole screen |
| `C` | Copy the sRGB color under the pointer |
| `Esc` or right-click | Cancel |

### While annotating

| Input | Action |
| --- | --- |
| `1` `2` `3` `4` | Pin, box, arrow, redact |
| `↩` | Finish the comment and return to the canvas |
| Arrow keys (`⇧` for 10 pt) | Nudge the selected annotation |
| `⌫` | Delete the selected annotation or redaction |
| `⌘Z` `⇧⌘Z` | Undo, redo |
| Pinch, `⌘+` `⌘-` `⌘0` | Zoom, fit to window |
| `⌘↩` | Copy for AI |

You can drag the thumbnail in the bottom-left corner into a chat or Finder.

### Nearby text in the instructions

A box takes only the words inside it. A pin or an arrow takes only the label or clause it points at, so the AI can find the right spot.

### Menu bar icon

You can hide the icon in Settings. The shortcut keeps working, and opening Pinpoint again brings you back to Settings. If another app takes over the shortcut, the icon returns so you can pick a new one.

### Language

The interface and the copied instructions are available in English and Simplified Chinese. They follow the system language by default, and you can switch in Settings.

## Install

Requires macOS 15 or later on Apple silicon.

Download `Pinpoint-x.y.z.zip` from Releases, unzip it, and move `Pinpoint.app` to Applications. The app is not notarized by Apple, so macOS blocks it the first time. Go to System Settings → Privacy & Security and click Open Anyway. Allow Screen Recording when asked on your first capture.

## Data and privacy

Capturing, text recognition and annotation all happen on your Mac. The app never connects to the internet, and the full source is here for you to check.

- Annotated images are saved in `~/.pinpoint/captures` and removed after 7 days by default. You can change both in Settings.
- Redaction rewrites the pixels of the exported image, and the hidden text is left out of the Markdown.
- To let you reopen annotations, the **unredacted original** stays in `~/.pinpoint/sessions`. Only your user account can read it, and it is removed together with its history entry.

## Development

```bash
bash Scripts/test.sh
```

Runs the tests. It also works with only the Command Line Tools installed.

```bash
bash Scripts/build-release.sh
```

Builds and signs the app, then writes `Pinpoint.app` and a zip to `dist/`.

```bash
bash Scripts/deploy-local.sh
```

Installs the app from `dist/` into `/Applications` and starts it. It does not rebuild, so run the previous command after changing code.

## License

[MIT](LICENSE)
