# AGY Pill (`agy-pill`)

[English](README.md) | 中文

面向 Windows 上 **Google Antigravity** 的轻量 Fluent 亚克力桌面伴侣。设计灵感来源于 Codex 的轻量级胶囊伙伴。悬浮胶囊显示实时任务状态，可打开快捷输入栏，并与 Antigravity 侧栏控制面板保持同步。

界面默认使用**英文**，也可切换为中文。

## 安装

AGY Pill 按标准 Antigravity 插件安装，使用 Antigravity CLI。桌面胶囊和控制面板 sidecar 运行在 **Windows 上的 Antigravity App**。CLI 可以安装和管理插件，但不会运行 sidecar。

在终端执行：

```bash
agy plugin install https://github.com/myzjc/agy-pill
```

如果安装本地检出目录：

```bash
agy plugin install ./agy-pill
```

然后确认插件已安装并启用：

```bash
agy plugin list
```

CLI 会把插件放到：

```text
~/.gemini/config/plugins/agy-pill/
```

在 Windows 上对应 `%USERPROFILE%\.gemini\config\plugins\agy-pill\`。安装后打开 Antigravity App。插件启用时，sidecar 会启动 `bin\agy-pill.exe`，桌面胶囊随即出现。

如果列表里显示为 disabled：

```bash
agy plugin enable agy-pill
```

也可以在 App 的 **Plugins > Installed** 中启用。卸载：

```bash
agy plugin uninstall agy-pill
```

官方安装说明见 [Plugins](https://antigravity.google/docs/plugins/) 和 [Marketplace](https://antigravity.google/docs/marketplace/)。

## 桌面胶囊

胶囊分为三个区域：

- **星标**：聚焦 Antigravity 窗口。
- **输入**：打开或关闭快捷消息栏。按 Enter 通过 `ConversationService` 发起新会话，按 Escape 关闭。如果无法创建会话，会复制提示词并聚焦 Antigravity。
- **波形**：显示或隐藏任务卡。五根音柱静止时为 `[5.5, 15.5, 9.5, 12.5, 4.8]`，并随当前任务状态变化。

拖动胶囊可在多块屏幕间移动，位置会自动保存。右键打开菜单。系统托盘可显示或隐藏胶囊、切换浅色/深色亚克力、切换语言、重置位置或退出。

任务进行中会显示任务卡，内容包括会话标题、当前步骤（如有）以及当前工具行。空闲状态在英文下显示 `Idle`，在中文下显示 `空闲`。

## 控制面板

在 Antigravity 中打开面板：

```markdown
[AGY Pill](sidecar://agy-pill/pill/)
```

面板包含胶囊、任务卡和输入栏的实时预览，以及：

- **语言**：English 或 中文
- **主题**：浅色或深色亚克力
- **透光度**：高透、标准、柔雾
- **缩放**：90%、100%、115%、130%
- **桌面**：显示或隐藏胶囊、切换任务卡、重置位置、重启胶囊
- **状态预览**：思考、编码、终端、待确认、完成

语言、主题、透光度和缩放会同时作用到控制面板和桌面胶囊。

## 外观

窗口使用透明 WPF 表面、宿主背景亚克力、细边框和较轻的外阴影。浅色主题会叠加一层很薄的白色，以提高可读性。弹出层带有简短的展开和收起动画。

| 设置 | 可选值 | 默认值 |
| --- | --- | --- |
| `language` | `en`、`zh` | `en` |
| `theme` | `light`、`dark` | `light` |
| `acrylicLevel` | `clear`、`standard`、`frosted` | `standard` |
| `scale` | 界面预设 `0.9`–`1.3`；运行时限制 `0.8`–`1.45` | `1.0` |

## 设置

共享设置文件位于：

```text
%USERPROFILE%\.gemini\antigravity\sidecar_data\agy-pill\settings.json
```

侧栏进程和 `agy-pill.exe` 都会读写这个文件。缺少 `language` 时按英文处理。

## 命令行

`bin\agy-pill.exe`：

- 无参数：启动或显示胶囊
- `--theme light` / `--theme dark`
- `--acrylic clear` / `--acrylic standard` / `--acrylic frosted`
- `--scale 1.0`
- `--reset`：移动到主屏幕工作区右下角
- `--hide` / `--show`
- `--demo thinking` / `--demo coding` / `--demo running` / `--demo waiting` / `--demo done`
- `--quit`

## 项目结构

- `src/AgyPill.cs`：WPF 桌面胶囊、弹出层、托盘和亚克力窗口
- `bin/agy-pill.exe`：编译后的桌面程序
- `sidecars/pill/main.mjs`：侧栏进程、实时日志监听和控制面板
- `skills/agy-pill/SKILL.md`：用于控制胶囊的 agent skill

## 许可证

本项目采用 MIT + NO CLAUDE License（`MITNC-1.0`）。全文见 [LICENSE](LICENSE)。
