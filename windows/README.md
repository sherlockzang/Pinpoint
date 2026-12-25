# Pinpoint for Windows

Pinpoint 是给 AI 写修改意见用的截图批注工具：按快捷键截图，在图上标出要改的地方，写下意见，再把带坐标、色值和附近文案的 Markdown 复制给 AI。

完全离线运行：没有联网请求、自动更新、统计或崩溃上报。

## 运行要求

- Windows 10 2004（Build 19041）或更高版本，或 Windows 11，x64
- 免安装、不需要管理员权限、不需要预装 .NET 运行时

## 安装与使用

1. 到 [Releases](https://github.com/sherlockzang/Pinpoint/releases) 下载 Windows 测试版的 zip（文件名带 `win-x64`）。
2. 解压到任意文件夹，双击运行 `Pinpoint.exe`。
   程序没有数字签名，第一次打开时可能出现「Windows 已保护你的电脑」。点「更多信息」，再点「仍要运行」。学校或公司管理的电脑可能不提供这个选项。
3. 按 `Alt+Q` 开始截图（可在设置中更换快捷键，默认避开微信 `Alt+A` 和 QQ `Ctrl+Alt+A`）。
4. 批注完成后按 `Ctrl+Enter`（或点击「复制给 AI」），标注图会保存到本地，Markdown 指令会复制到剪贴板，直接粘贴给 AI 即可。

## 主要功能

- 框选区域、单击截取窗口、`Enter` 截取整个屏幕
- 放大镜实时取色，按 `C` 复制 sRGB 色值
- 四种批注：单点（`1`）、框选（`2`）、箭头（`3`）、不可逆像素打码（`4`）
- 拖动、缩放批注，方向键微调（`Shift` + 方向键步长 10 px）
- 缩放和平移画布：`Ctrl` + 滚轮缩放，`Ctrl` + `+` / `-` / `0` 缩放与适应窗口，放大后滚轮平移（`Shift` + 滚轮横向平移）
- 离线文字识别（调用系统自带 `Windows.Media.Ocr`），自动附上附近文案
- 隐私打码直接改写像素，被遮住的文字不会出现在 Markdown 中，色值也从打码后的图像采样
- 最近截图历史、重新打开批注、自动清理旧截图（仅清理 Pinpoint 自己生成或记录在历史里的文件）
- 编号颜色切换、中英双语、浅色/深色主题、开机自启、可隐藏系统托盘图标（快捷键被占用时图标会自动重新出现）
- 支持从左下角缩略图拖出 PNG（仅复制，不移动原文件）

## 快捷键一览

| 场景 | 快捷键 | 说明 |
| --- | --- | --- |
| 全局 | `Alt+Q`（可改） | 开始截图 |
| 选区 | `Enter` | 截取当前显示器 |
| 选区 | `C` | 复制光标处 sRGB 色值 |
| 选区 | `Esc` / 右键 | 取消截图 |
| 画布 | `1` / `2` / `3` / `4` | 切换单点 / 框选 / 箭头 / 打码 |
| 画布 | `Ctrl+Z` / `Ctrl+Shift+Z` / `Ctrl+Y` | 撤销 / 重做 |
| 画布 | `Delete` / `Backspace` | 删除选中批注或打码 |
| 画布 | 方向键 / `Shift` + 方向键 | 微调选中批注 1 px / 10 px |
| 画布 | `Ctrl` + 滚轮 / `Ctrl` + `+` `-` `0` | 缩放 / 适应窗口 |
| 编辑器 | `Ctrl+Enter` | 复制给 AI 并保存 PNG |
| 输入框 | `Enter` / `Esc` | 结束输入回到画布（拼音选字期间不拦截） |

## 数据存放位置

- 配置文件：`%APPDATA%\Pinpoint\config.json`
- 截图与会话：`%USERPROFILE%\.pinpoint\`（`captures\` 保存导出图，`sessions\` 保存可重新打开的原始截图和批注状态，`history.json` 保存最近记录）

## 从源码构建

需要 .NET 10 SDK（Windows 环境）：

```powershell
dotnet build windows/Pinpoint.sln -c Release
dotnet test windows/Pinpoint.sln -c Release --no-build --filter "Category!=E2E"
dotnet publish windows/Pinpoint.App/Pinpoint.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -o publish/Pinpoint
```
