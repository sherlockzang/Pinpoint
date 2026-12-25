# Pinpoint Windows 移植说明（PORTING.md）

目标平台：Windows 10 2004（Build 19041）及以上 / Windows 11，x64，C# + WPF，.NET 10，单常驻进程，自包含单文件发布（不开启裁剪）。

## 1. 对照表

### `Sources/PinpointCore/`

| Mac Swift 文件 | Windows C# 文件 | 状态 | 说明 |
| --- | --- | --- | --- |
| `Geometry/CoordinateMapper.swift` | `Pinpoint.Core/Geometry/CoordinateMapper.cs` + `Primitives.cs` | 已移植 | 增加 Windows 多显示器、PerMonitorV2 物理/逻辑像素互转及负坐标测试；全部四舍五入使用 `MidpointRounding.AwayFromZero`。 |
| `Geometry/CanvasViewport.swift` | `Pinpoint.Core/Geometry/CanvasViewport.cs` | 已移植 | 完整移植缩放锚点、边界钳制和平移几何。 |
| `Models/AnnotationModels.swift` | `Pinpoint.Core/Models/AnnotationModels.cs` | 已移植 | `AnnotationKind`、`AnnotationItem`、`RedactionRegion`、`AnnotationDocument`、`AnnotationSnapshot`、`UndoRedoStack`。 |
| `Models/CaptureModels.swift` | `Pinpoint.Core/Models/CaptureModels.cs` | 已移植 | `ScaleLabel` 改为最多保留两位小数（如 `1.25x`、`1.5x`、`2x`），使用 `CultureInfo.InvariantCulture`。 |
| `Models/Localization.swift` | `Pinpoint.Core/Models/Localization.cs` | 已移植 | 使用 `AsyncLocal<DisplayLanguage?>` 实现测试作用域语言覆盖。 |
| `Models/PinpointConfig.swift` | `Pinpoint.Core/Models/PinpointConfig.cs` | 已移植 | 默认快捷键改为 `Alt+Q`，配置存放 `%APPDATA%\Pinpoint\config.json`；新用户默认跟随系统，去掉 Mac 版「老用户保持中文」迁移逻辑。 |
| `Models/ProcessIPC.swift` | `Pinpoint.App/Shell/SingleInstanceManager.cs` | 已移植 | Windows 为单常驻进程，改为命名 `Mutex` + `NamedPipeServerStream` 实现二次启动唤醒设置窗口。 |
| `Color/ColorSampler.swift` | `Pinpoint.Core/Color/ColorSampler.cs` | 已移植 | 纯像素缓冲区采样、反预乘、放大镜 11×11 采样块与 Display P3 → sRGB 线性矩阵转换；WPF ICC 转换封装在 `AnnotationRenderer.ConvertToSrgbBitmap`。 |
| `OCR/OCRMatcher.swift` | `Pinpoint.Core/OCR/OCRMatcher.cs` | 已移植 | 词级匹配、长句截取、相邻控件分割及打码后文字剔除。 |
| `OCR/OCREngine.swift` | `Pinpoint.App/Ocr/WindowsOcrEngine.cs` + `Pinpoint.Core/OCR/OcrLineAssembler.cs` | 部分移植 | 改为系统离线 `Windows.Media.Ocr`；优先简体中文语言包，无中文包时回退系统已有语言；超 `MaxImageDimension` 时等比缩小并回算坐标。因 CI Runner 安装 `zh-CN` 语言包超时，中文识别测试目前在 CI 中 `[SKIP]`，见「没有验证的内容」。 |
| `Export/MarkdownPromptGenerator.swift` | `Pinpoint.Core/Export/MarkdownPromptGenerator.cs` | 已移植 | 单位改为 `px`，截图尺寸文案改为 Windows 规定格式，数字格式固定 `InvariantCulture`。 |
| `Export/CaptureStorage.swift` | `Pinpoint.Core/Export/CaptureStorage.cs` | 已移植 | 保留 `%USERPROFILE%\.pinpoint` 目录结构、文件名正则保护、历史记录与孤立会话清理；Windows 路径比较使用不区分大小写。 |
| `Export/CaptureExporter.swift` | `Pinpoint.App/Export/CaptureExporter.cs` | 已移植 | 渲染导出 PNG、保存原图与会话 JSON、更新历史并执行自动清理。 |
| `Rendering/AnnotationRenderer.swift` | `Pinpoint.App/Rendering/AnnotationRenderer.cs` + `Pinpoint.Core/Rendering/PixelMosaic.cs` | 已移植 | CPU 不可逆块马赛克 + 原生像素分辨率 WPF `DrawingVisual`/`RenderTargetBitmap` 绘制方框、箭头（从钳制后的编号圆心出发）和编号徽章；使用 `PngBitmapEncoder` 无损编码。 |
| `Rendering/ImageScaler.swift` | `Pinpoint.App/Ocr/WindowsOcrEngine.cs`（按需缩放） | 部分移植 | OCR 超大图像缩放通过 `TransformedBitmap` 实现；画布预览使用 WPF GPU `BitmapScalingMode.HighQuality`。未单独移植独立 CPU 重采样类。 |
| `Capture/ScreenCaptureService.swift` | `Pinpoint.App/Capture/ScreenCaptureService.cs` | 已移植 | 先截取全部显示器再显示选区窗口；GDI `BitBlt` 后强制将 alpha 通道置为 `255`；在物理像素上逐像素裁剪。 |
| `Capture/WindowContextInspector.swift` | `Pinpoint.App/Capture/WindowContextInspector.cs` + `Pinpoint.Core/Capture/WindowSelectionLogic.cs` | 已移植 | 使用 `DWMWA_EXTENDED_FRAME_BOUNDS` 获取真实窗口边界，跳过 `DWMWA_CLOAKED`/最小化/透明窗口与桌面任务栏；支持 `ApplicationFrameHost` 子窗口查找 UWP 应用进程名。 |

### `Sources/Pinpoint/`

| Mac Swift 文件 | Windows C# 文件 | 状态 | 说明 |
| --- | --- | --- | --- |
| `main.swift` | `Pinpoint.App/App.xaml` + `App.xaml.cs` | 已移植 | 单常驻进程入口，支持 `--capture-gallery`、`--instance-id`、`--open-settings` 等参数。 |
| `AppDelegate.swift` | `Pinpoint.App/Shell/AppCoordinator.cs` | 已移植 | 单进程内协调托盘、热键、选区、编辑器、设置及启动后 2 秒自动清理。 |
| `CaptureSessionDelegate.swift` | `Pinpoint.App/Shell/AppCoordinator.cs` | 已移植 | Windows 单进程架构无需独立截图子进程。 |
| `SettingsProcessDelegate.swift` | `Pinpoint.App/Shell/AppCoordinator.cs` | 已移植 | Windows 单进程架构无需独立设置子进程。 |
| `ProcessMenuSetup.swift` | 不适用 | 未移植 | macOS 应用主菜单栏（Windows 无全局菜单栏）。 |
| `MenuBarController.swift` | `Pinpoint.App/Shell/TrayIconController.cs` | 已移植 | 基于 Win32 `Shell_NotifyIconW` + WPF `ContextMenu`，去掉屏幕录制授权项，快捷键冲突时自动显示托盘图标并提示更换，文件显示改为 `explorer.exe /select`。 |
| `StatusGlyph.swift` | `Pinpoint.App/Shell/StatusGlyph.cs` | 已移植 | 代码矢量绘制取景框+图钉图标，随系统任务栏浅深色切换黑白前景色。 |
| `HotKeyManager.swift` | `Pinpoint.App/Shell/GlobalHotKeyManager.cs` | 已移植 | `RegisterHotKey` + `MOD_NOREPEAT`，通过隐藏 `HwndSource` 接收 `WM_HOTKEY`。 |
| `LoginItemManager.swift` | `Pinpoint.App/Shell/StartupManager.cs` | 已移植 | 读写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`。 |
| `SelectionOverlayController.swift` | `Pinpoint.App/Capture/SelectionOverlayController.cs` + `SelectionOverlayWindow.xaml(.cs)` | 已移植 | 每显示器独立无边框窗口，`SetWindowPos` 物理像素定位，禁用 IME，解包 `Key.System` 保证 `Alt` 未松开时 `Esc`/`Enter`/`C` 立即可用。 |
| `AnnotationEditorController.swift` | `Pinpoint.App/Editor/AnnotationEditorWindow.xaml(.cs)` | 已移植 | Windows 原生窗口外观，工具栏、撤销重做、剪贴板重试与序列号回滚、关闭确认（`HasUnsavedWork`）。 |
| `AnnotationCanvasView.swift` | `Pinpoint.App/Editor/AnnotationCanvasControl.cs` | 已移植 | 禁用 IME、`1`–`4` 切工具、`Ctrl`+滚轮缩放、放大后滚轮与 `Shift`+滚轮平移、`WM_MOUSEHWHEEL` 横向滚轮支持。 |
| `AnnotationSidebarView.swift` | `Pinpoint.App/Editor/AnnotationSidebarControl.xaml(.cs)` | 已移植 | 编号卡片、可自动增高输入框、坐标（`px`）、色值与附近文字。 |
| `GrowingTextField.swift` | `Pinpoint.App/Editor/GrowingTextBox.cs` | 已移植 | 保持 IME 开启，忽略 `Key.ImeProcessed`，普通 `Enter`/`Esc` 结束输入回到画布。 |
| `DraggableThumbnailChip.swift` | `Pinpoint.App/Editor/DraggableThumbnailChip.xaml(.cs)` | 已移植 | `DragDrop.DoDragDrop(..., DragDropEffects.Copy)` 仅允许复制。 |
| `SettingsWindowController.swift` | `Pinpoint.App/Shell/SettingsWindow.xaml(.cs)` | 已移植 | 去掉屏幕录制授权区域；其余设置项完整移植，含语言即时切换、快捷键录制、保存位置、编号颜色、自动清理、OCR 可用性提示、关闭行为、隐藏托盘图标与开机自启。 |
| `SurfaceColors.swift` | `Pinpoint.App/Themes/LightTheme.xaml` + `DarkTheme.xaml` + `ThemeManager.cs` | 已移植 | 浅深色资源字典、标题栏 `DWMWA_USE_IMMERSIVE_DARK_MODE` 及系统主题监听。 |

## 2. 没有验证的内容

以下项目受限于 GitHub Actions `windows-latest` 云端环境，尚未在真实物理设备或交互环境中验证，不标记为已通过：

1. **真实高缩放屏幕（125%、150%、175%、200%）**：Core 坐标换算已覆盖单元测试，但未在真实高 DPI 显示器上验证窗口像素对齐、放大镜与导出图逐像素一致性。
2. **多显示器与混合缩放、负坐标副屏**：纯函数已通过单元测试，未在真实双屏/三屏（含左侧或上方副屏）设备上验证 `SetWindowPos` 定位与跨屏截图。
3. **真实中文输入法（拼音选字）**：代码中已在画布/选区禁用 IME 并在输入框忽略 `Key.ImeProcessed`，但未在真实微软拼音/搜狗/微信输入法下验证 `C`、`1`–`4`、`Enter`、`Esc` 的手感。
4. **简体中文离线 OCR（`zh-CN` / `zh-Hans`）**：云端 `windows-latest` Runner 尝试安装 `Language.OCR~~~zh-CN~0.0.1.0` 超过 90 秒超时，中文识别测试在 CI 中标记为 `[SKIP]`；英文识别测试与超 `MaxImageDimension` 缩放识别测试已在云端通过。
5. **拖拽 PNG 到第三方聊天软件/编辑器**：代码中严格使用 `DragDropEffects.Copy`，未在微信、QQ、Slack、Teams 或资源管理器真实拖拽验证。
6. **微软商店（UWP）应用窗口识别**：已实现 `ApplicationFrameHost` 子窗口 PID 解析，未在真实商店应用（如设置、计算器）上实测。
7. **真实重启/重新登录开机自启**：已实现 `HKCU\...\Run` 写入与清理，未做重启验证。
8. **真实系统任务栏浅深色图标外观**：矢量 `StatusGlyph` 已实现并随 `SystemUsesLightTheme` 切换黑白，未在真实 Windows 11/10 任务栏角落目测确认。
9. **全局快捷键冲突真实抢占**：托盘菜单的冲突提示UI已截图验证，未与微信/QQ 同机实测冲突恢复流程。

## 3. 自行决定

1. **采用 xUnit v3 测试框架**：为了原生支持 `Assert.Skip(...)` 如实标注缺少中文 OCR 语言包的测试，且不引入额外第三方断言库。
2. **采用 Win32 `Shell_NotifyIconW` + WPF `ContextMenu` 实现托盘**：避免引入 WinForms（`UseWindowsForms`）依赖，保持纯 WPF 单框架。
3. **使用环境变量支持测试隔离**：`PINPOINT_APPDATA_DIR`、`PINPOINT_HOME_DIR`、`PINPOINT_INSTANCE_ID` 与 `--instance-id`，确保端到端测试不污染用户真实目录与单实例互斥体。
4. **自定义深浅色 `ComboBox` 样式**：WPF 默认 `ComboBox` 在深色模式下仍显示浅灰底色，因此在 `App.xaml` 添加了轻量化样式以保持深色设置窗口视觉一致。
5. **单文件发布时禁用裁剪（`PublishTrimmed=false`）**：按 WPF 官方要求禁用裁剪，使用 `IncludeNativeLibrariesForSelfExtract=true` 确保自包含单文件解压即用。
6. **CI 中为 `Add-WindowsCapability` 添加 90 秒超时**：避免 Windows Update 慢或不可达时卡死整个流水线；超时后继续执行测试并如实将中文 OCR 测试标为 `[SKIP]`。
7. **图库截图直接渲染窗口内容根元素（`RenderVisualToPixelBuffer` / `SaveVisualPng`）**：避免 `RenderTargetBitmap.Render(window)` 包含窗口边框偏移导致截图边缘不整齐。

## 4. 已知问题

1. **`RenderTargetBitmap` 截图预览不含 Windows 窗口标题栏**：CI 上传的图库截图仅包含窗口客户区，真实运行时的原生标题栏会随 `DWMWA_USE_IMMERSIVE_DARK_MODE` 切换浅深色。
2. **Windows 自带 `Windows.Media.Ocr` 依赖系统语言包**：若用户机器未安装任何 OCR 语言包（如精简版系统），文字识别将诚实跳过并在设置与工具栏说明原因。
3. **GDI `BitBlt` 对部分硬件加速独占全屏或受 DRM 保护的内容可能返回黑屏**：这是 Win32 GDI 截图的固有限制；当前未引入 `Windows.Graphics.Capture` 备用通道。
4. **WPF `GrowingTextBox` 换行模式**：与 Mac 版一致，普通 `Enter` 结束输入回到画布，暂未单独绑定 `Shift+Enter` 换行。
5. **GitHub Actions Runner Node.js 20 警告**：官方 `actions/checkout@v4`、`actions/setup-dotnet@v4`、`actions/upload-artifact@v4` 当前会在 CI 注释中提示 Node.js 20 弃用迁移，不影响构建结果。
