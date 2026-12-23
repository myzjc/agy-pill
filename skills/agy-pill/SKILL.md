---
name: agy-pill
description: Control and customize the Fluent Design Acrylic floating desktop bar (agy-pill) on Windows — show, hide, toggle task flyout, reset screen position, switch Light/Dark Acrylic theme, adjust scale, language, or open its control panel.
---

# AGY Pill (`/agy-pill`)

Manage the **AGY Pill** Windows 11 Fluent acrylic desktop companion for Antigravity.

## Control Panel

To open the visual control card in Antigravity's side pane, emit:

```markdown
[AGY Pill](sidecar://agy-pill/pill/)
```

## CLI Flags (`~/.gemini/config/plugins/agy-pill/bin/agy-pill.exe`)

- `(no args)` — Starts or reveals the floating desktop bar.
- `--theme light` / `--theme dark` — Switches between Fluent Light Acrylic and Fluent Dark Acrylic.
- `--acrylic clear` / `--acrylic standard` / `--acrylic frosted` — Sets acrylic clarity.
- `--scale 1.0` — Sets UI scale.
- `--reset` — Resets position to the bottom-right of the primary monitor.
- `--hide` / `--show` — Hides to system tray or reveals on desktop.
- `--demo thinking` / `--demo coding` / `--demo running` / `--demo waiting` / `--demo done` — Previews the task flyout and 5-bar waveform animation.
- `--quit` — Cleanly exits the floating companion process.
