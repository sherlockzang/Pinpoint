<img src="docs/images/icon.png" width="96" alt="Pinpoint 图标">

# Pinpoint

简体中文 | [English](README.en.md)

给 AI 写修改意见用的 macOS 截图批注工具。截一张图，在上面标出要改的地方，按 `⌘↩`，剪贴板里就是一份带坐标、色值和控件文字的 Markdown 指令，直接粘贴给 Claude、Cursor 或 Antigravity。

![批注窗口](docs/images/editor.png)

## 用法

1. 按 `⌥A`（可在设置里更换）开始截图。
2. 拖动框选，或单击截取整个窗口。
3. 在图上添加批注，写下修改意见。
4. 按 `⌘↩`「复制给 AI」，粘贴到对话里。

![选择区域](docs/images/capture.png)

### 截图时

| 操作 | 作用 |
| --- | --- |
| 拖动 | 框选区域 |
| 单击 | 截取鼠标下的窗口 |
| `↩` | 截取整个屏幕 |
| `C` | 复制鼠标处的 sRGB 色值 |
| `Esc` 或右键 | 取消 |

### 批注时

| 操作 | 作用 |
| --- | --- |
| `1` `2` `3` `4` | 单点、框选、箭头、打码 |
| `↩` | 写完意见，回到画布 |
| 方向键（加 `⇧` 为 10 pt） | 微调选中的批注 |
| `⌫` | 删除选中的批注或打码 |
| `⌘Z` `⇧⌘Z` | 撤销、重做 |
| 双指捏合，`⌘+` `⌘-` `⌘0` | 缩放，适合窗口 |
| `⌘↩` | 复制给 AI |

左下角的缩略图可以直接拖进聊天窗口或访达。

### 指令里的附近文案

框选只取框内的文字，单点和箭头只取指向处的那个控件或那半句话，方便 AI 找准位置。

### 语言

界面和复制出的指令都支持简体中文和英文，默认跟随系统，可在设置里切换。

## 安装

需要 macOS 15 或更高版本，Apple 芯片。

从 Releases 下载 `Pinpoint-x.y.z.zip`，解压后把 `Pinpoint.app` 放进「应用程序」。应用没有经过 Apple 公证，首次打开会被拦下，需要到「系统设置 → 隐私与安全性」点「仍要打开」。首次截图时按提示授予「屏幕录制」权限。

## 数据与隐私

截图、文字识别和批注都在本机完成，应用不联网。源码全部公开，可以自己查证。

- 标注图默认存放在 `~/.pinpoint/captures`，超过 7 天自动清理，可在设置里修改。
- 打码直接改写导出图片的像素，被遮住的文字也不会出现在 Markdown 里。
- 为了能「重新打开批注」，**未打码的原图**会保留在 `~/.pinpoint/sessions`，只有当前用户可读，随历史记录一起清理。

## 开发

```bash
bash Scripts/test.sh
```

运行测试。没有完整 Xcode、只装了命令行工具时也能用。

```bash
bash Scripts/build-release.sh
```

编译、签名，并在 `dist/` 生成 `Pinpoint.app` 和压缩包。

```bash
bash Scripts/deploy-local.sh
```

把 `dist/` 里的应用安装到 `/Applications` 并启动。它不会重新编译，改过代码要先运行上一条。

### 结构

- `Sources/PinpointCore`：数据模型、坐标换算、取色、文字匹配、渲染、Markdown 生成、存储与清理，不依赖 AppKit。
- `Sources/Pinpoint`：AppKit 界面。常驻的菜单栏进程不创建窗口，截图、批注和设置分别在 `--capture`、`--edit`、`--settings` 子进程里运行，关闭后内存全部归还系统。

## 许可证

[MIT](LICENSE)
