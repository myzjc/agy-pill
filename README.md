# AGY Pill (`agy-pill`)

English | [中文](README.zh.md)

Minimal Fluent acrylic desktop companion for **Google Antigravity** on Windows. The design is inspired by Codex's lightweight capsule companion. A small floating pill shows live agent status, opens a quick composer, and stays in sync with a control panel in the Antigravity side pane.

The interface defaults to **English**. Chinese remains available.

## Install

AGY Pill is a standard Antigravity plugin. Install it with the Antigravity CLI. The desktop pill and the control-panel sidecar run in the **Antigravity App on Windows**. The CLI can install and manage the plugin, but it does not run sidecars.

From a shell:

```bash
agy plugin install https://github.com/myzjc/agy-pill
```

To install a local checkout instead:

```bash
agy plugin install ./agy-pill
```

Then confirm the plugin is installed and enabled:

```bash
agy plugin list
```

The CLI stages the plugin at:

```text
~/.gemini/config/plugins/agy-pill/
```

On Windows this is `%USERPROFILE%\.gemini\config\plugins\agy-pill\`. After install, open the Antigravity App. While the plugin is enabled, the sidecar starts `bin\agy-pill.exe` and the floating pill appears.

If the plugin is listed as disabled:

```bash
agy plugin enable agy-pill
```

You can also enable it in the App under **Plugins > Installed**. To remove it:

```bash
agy plugin uninstall agy-pill
```

Official install reference: [Plugins](https://antigravity.google/docs/plugins/) and [Marketplace](https://antigravity.google/docs/marketplace/).

## Desktop pill

The pill has three zones:

- **Star**: Focus the Antigravity window.
- **Compose**: Open or close the quick message bar. Enter starts a new conversation through `ConversationService`. Escape closes the bar. If the conversation cannot be created, the prompt is copied and Antigravity is focused.
- **Waveform**: Show or hide the task card. The five bars rest at `[5.5, 15.5, 9.5, 12.5, 4.8]` and animate with the current agent state.

Drag the pill to move it across monitors. The position is saved. Right-click for the context menu. The tray icon can show or hide the pill, switch light/dark acrylic, switch language, reset the position, or quit.

The task card appears while a task is active and shows the conversation title, the current step when there is one, and the current tool line. Idle status reads `Idle` in English and `空闲` in Chinese.

## Control panel

Open the panel from Antigravity:

```markdown
[AGY Pill](sidecar://agy-pill/pill/)
```

The panel includes a live preview of the pill, task card, and composer, plus:

- **Language**: English or 中文
- **Theme**: Light or Dark acrylic
- **Clarity**: Clear, Standard, or Frosted
- **Scale**: 90%, 100%, 115%, or 130%
- **Desktop**: show or hide the pill, toggle the task card, reset position, restart the pill
- **Status preview**: Thinking, Coding, Terminal, Waiting, Done

Language, theme, clarity, and scale apply to both the panel and the desktop pill.

## Appearance

Windows are transparent WPF surfaces with host-backdrop acrylic, hairline borders, and a light outer shadow. Light theme adds a thin white wash for readability. Flyouts open and close with a short animation.

| Setting | Values | Default |
| --- | --- | --- |
| `language` | `en`, `zh` | `en` |
| `theme` | `light`, `dark` | `light` |
| `acrylicLevel` | `clear`, `standard`, `frosted` | `standard` |
| `scale` | UI presets `0.9`–`1.3`; runtime clamp `0.8`–`1.45` | `1.0` |

## Settings

Shared settings live at:

```text
%USERPROFILE%\.gemini\antigravity\sidecar_data\agy-pill\settings.json
```

The sidecar and `agy-pill.exe` both read and write this file. Missing `language` is treated as English.

## CLI

`bin\agy-pill.exe`:

- no arguments: start or reveal the pill
- `--theme light` / `--theme dark`
- `--acrylic clear` / `--acrylic standard` / `--acrylic frosted`
- `--scale 1.0`
- `--reset`: move to the bottom-right of the primary work area
- `--hide` / `--show`
- `--demo thinking` / `--demo coding` / `--demo running` / `--demo waiting` / `--demo done`
- `--quit`

## Project layout

- `src/AgyPill.cs`: WPF desktop pill, flyouts, tray, and acrylic windows
- `bin/agy-pill.exe`: compiled desktop app
- `sidecars/pill/main.mjs`: sidecar process, live transcript watch, and control panel
- `skills/agy-pill/SKILL.md`: agent skill for controlling the pill

## License

This project is licensed under the MIT + NO CLAUDE License (`MITNC-1.0`). See [LICENSE](LICENSE).
