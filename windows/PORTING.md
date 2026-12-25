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
| `Models/ProcessIPC.swift` | `Pinpoint.App/Shell/SingleInstanceManager.cs` | 已移植 | Windows 为单常驻进程，改为命名 `Mutex` + `NamedPipeServerStream` 实现二次启动唤醒设置窗口；发送消息前调用 `AllowSetForegroundWindow(ASFW_ANY)` 让设置窗口能置于前台。 |
| `Color/ColorSampler.swift` | `Pinpoint.Core/Color/ColorSampler.cs` | 已移植 | 纯像素缓冲区采样、反预乘、放大镜 11×11 采样块与 Display P3 → sRGB 线性矩阵转换（GDI `BitBlt` 直接产出 sRGB 像素，已删除未使用的 `ConvertToSrgbBitmap`）。 |
| `OCR/OCRMatcher.swift` | `Pinpoint.Core/OCR/OCRMatcher.cs` | 已移植 | 词级匹配、长句截取、相邻控件分割及打码后文字剔除。 |
| `OCR/OCREngine.swift` | `Pinpoint.App/Ocr/WindowsOcrEngine.cs` + `Pinpoint.Core/OCR/OcrLineAssembler.cs` | 部分移植 | 改为系统离线 `Windows.Media.Ocr`；优先简体中文语言包，无中文包时回退系统已有语言；超 `MaxImageDimension` 时等比缩小并回算坐标。因 CI Runner 安装 `zh-CN` 语言包超时，中文识别测试目前在 CI 中 `[SKIP]`，见「没有验证的内容」。 |
| `Export/MarkdownPromptGenerator.swift` | `Pinpoint.Core/Export/MarkdownPromptGenerator.cs` | 已移植 | 单位改为 `px`，截图尺寸文案改为 Windows 规定格式，数字格式固定 `InvariantCulture`。 |
| `Export/CaptureStorage.swift` | `Pinpoint.Core/Export/CaptureStorage.cs` | 已移植 | 保留 `%USERPROFILE%\.pinpoint` 目录结构、文件名正则保护、历史记录与孤立会话清理；Windows 路径比较使用不区分大小写。 |
| `Export/CaptureExporter.swift` | `Pinpoint.App/Export/CaptureExporter.cs` | 已移植 | 渲染导出 PNG、保存原图与会话 JSON、更新历史；导出成功后的自动清理异常被隔离，不会让整次导出算失败。 |
| `Rendering/AnnotationRenderer.swift` | `Pinpoint.App/Rendering/AnnotationRenderer.cs` + `Pinpoint.Core/Rendering/PixelMosaic.cs` | 已移植 | CPU 不可逆块马赛克 + 原生像素分辨率 WPF `DrawingVisual`/`RenderTargetBitmap` 绘制方框、箭头（从钳制后的编号圆心出发）和编号徽章；使用 `PngBitmapEncoder` 无损编码。 |
| `Rendering/ImageScaler.swift` | `Pinpoint.App/Ocr/WindowsOcrEngine.cs`（按需缩放） | 部分移植 | OCR 超大图像缩放通过 `TransformedBitmap` 实现；画布预览使用 WPF GPU `BitmapScalingMode.HighQuality`。未单独移植独立 CPU 重采样类。 |
| `Capture/ScreenCaptureService.swift` | `Pinpoint.App/Capture/ScreenCaptureService.cs` | 已移植 | 先截取全部显示器再显示选区窗口；GDI `BitBlt`（`SetLastError=true`）检查返回值，失败抛出异常提示用户而非返回黑图；成功后强制将 alpha 通道置为 `255`；在物理像素上逐像素裁剪。 |
| `Capture/WindowContextInspector.swift` | `Pinpoint.App/Capture/WindowContextInspector.cs` + `Pinpoint.Core/Capture/WindowSelectionLogic.cs` | 已移植 | 使用 `DWMWA_EXTENDED_FRAME_BOUNDS` 获取真实窗口边界，跳过 `DWMWA_CLOAKED`/最小化/透明窗口与桌面任务栏；支持 `ApplicationFrameHost` 子窗口查找 UWP 应用进程名。 |

### `Sources/Pinpoint/`

| Mac Swift 文件 | Windows C# 文件 | 状态 | 说明 |
| --- | --- | --- | --- |
| `main.swift` | `Pinpoint.App/App.xaml` + `App.xaml.cs` | 已移植 | 单常驻进程入口，支持 `--capture-gallery`、`--instance-id`、`--open-settings`；已删除早期留下的 `MainWindow` 与旧截图参数；监听 `SessionEnding` 并设置 `DispatcherUnhandledException` 兜底。 |
| `AppDelegate.swift` | `Pinpoint.App/Shell/AppCoordinator.cs` | 已移植 | 单进程内协调托盘、热键、选区、编辑器、设置及启动后 2 秒自动清理；退出前询问批注窗口（`TryQuit`），重新打开失败按 Mac 文案弹窗提示，打开截图目录捕获异常，显示设置时调用 `SetForegroundWindow`；批注窗口开着时设置窗口临时置顶，避免被它挡住；批注窗口关闭或取消截图后主动回收内存。 |
| `CaptureSessionDelegate.swift` | `Pinpoint.App/Shell/AppCoordinator.cs` | 已移植 | Windows 单进程架构无需独立截图子进程；保留 `applicationShouldTerminate` 与 `reopenExistingSession` 行为。 |
| `SettingsProcessDelegate.swift` | `Pinpoint.App/Shell/AppCoordinator.cs` | 已移植 | Windows 单进程架构无需独立设置子进程。 |
| `ProcessMenuSetup.swift` | 不适用 | 未移植 | macOS 应用主菜单栏（Windows 无全局菜单栏）。 |
| `MenuBarController.swift` | `Pinpoint.App/Shell/TrayIconController.cs` + `App.xaml` | 已移植 | 基于 Win32 `Shell_NotifyIconW` + WPF `ContextMenu`，监听 `TaskbarCreated` 重建图标（主屏缩放变化时系统也会广播这条消息，图标其实还在，所以每次添加前先 `NIM_DELETE`），`NIM_ADD` 失败时定时重试，转义动态标题中的 `_`；在 `App.xaml` 补齐 `ContextMenu`/`MenuItem`/`Separator` 浅深色样式（含子菜单、悬停与禁用状态）。已删除模拟卡片 `BuildMenuPreviewCard`，CI 中英文浅深色截图均为真实 `ContextMenu` 展开最近截图子菜单的屏幕截取。 |
| `StatusGlyph.swift` | `Pinpoint.App/Shell/StatusGlyph.cs` | 已移植 | 代码矢量绘制取景框+图钉图标，随系统任务栏浅深色切换黑白前景色。 |
| `HotKeyManager.swift` | `Pinpoint.App/Shell/GlobalHotKeyManager.cs` | 已移植 | `RegisterHotKey` + `MOD_NOREPEAT`，通过隐藏 `HwndSource` 接收 `WM_HOTKEY`。 |
| `LoginItemManager.swift` | `Pinpoint.App/Shell/StartupManager.cs` | 已移植 | 读写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`。 |
| `SelectionOverlayController.swift` | `Pinpoint.App/Capture/SelectionOverlayController.cs` + `SelectionOverlayWindow.xaml(.cs)` | 已移植 | 每显示器独立无边框窗口，`SetWindowPos` 物理像素定位；补齐 `MouseEnter` 切焦点与 `MouseLeave` 清除十字线/放大镜（拖动时不清除）；选区激活期间挂载 `WH_KEYBOARD_LL` 低级键盘钩子拦截 `Alt+Esc`（松开与未松开 `Alt` 时均按一次 `Esc` 立即关闭）；仅设 `SetIsInputMethodEnabled(false)`，已去掉 `PreferredImeState = Off`。 |
| `AnnotationEditorController.swift` | `Pinpoint.App/Editor/AnnotationEditorWindow.xaml(.cs)` + `ConfirmDiscardDialog.xaml(.cs)` | 已移植 | `Topmost="True"`（与 Mac `.floating` 对齐），自定义放弃确认框（按钮为「继续编辑」默认 / 「放弃」）；`OnWindowClosing` 同步决定 `e.Cancel` 不再重入调用 `Close()`；确认框开着时再次要求退出或注销，只把确认框提到前面（对应 Mac 版的 `attachedSheet == nil`）；`ExportForDragging` 捕获异常并提示保存失败，保留窗口与批注。 |
| `AnnotationCanvasView.swift` | `Pinpoint.App/Editor/AnnotationCanvasControl.cs` | 已移植 | 仅设 `SetIsInputMethodEnabled(false)`（已去掉 `PreferredImeState = Off`）、`1`–`4` 切工具、`Ctrl`+滚轮缩放、放大后滚轮与 `Shift`+滚轮平移、`WM_MOUSEHWHEEL` 横向滚轮支持。 |
| `AnnotationSidebarView.swift` | `Pinpoint.App/Editor/AnnotationSidebarControl.xaml(.cs)` | 已移植 | 编号卡片、可自动增高输入框、坐标（`px`）、色值与附近文字。 |
| `GrowingTextField.swift` | `Pinpoint.App/Editor/GrowingTextBox.cs` | 已移植 | 保持 IME 开启，忽略 `Key.ImeProcessed`，普通 `Enter`/`Esc` 结束输入回到画布。 |
| `DraggableThumbnailChip.swift` | `Pinpoint.App/Editor/DraggableThumbnailChip.xaml(.cs)` | 已移植 | `DragDrop.DoDragDrop(..., DragDropEffects.Copy)` 仅允许复制。 |
| `SettingsWindowController.swift` | `Pinpoint.App/Shell/SettingsWindow.xaml(.cs)` | 已移植 | 去掉屏幕录制授权区域；保存配置、打开截图目录及立即清理均捕获异常并向用户弹窗提示。 |
| `SurfaceColors.swift` | `Pinpoint.App/Themes/LightTheme.xaml` + `DarkTheme.xaml` + `ThemeManager.cs` | 已移植 | 浅深色资源字典、标题栏 `DWMWA_USE_IMMERSIVE_DARK_MODE` 及系统主题监听。 |

### 未逐条移植的 Mac 测试（43 个 `Tests/PinpointTests/` 中）

其余核心逻辑与渲染/存储测试均已移植至 `Pinpoint.Core.Tests` 与 `Pinpoint.App.Tests`。以下 5 项因平台差异或已移除旧逻辑未按原样移植：

1. `updatingFromAChineseOnlyVersionKeepsChinese` — Windows 版无「仅中文旧版本」升级历史，按需求新装默认跟随系统语言。
2. `newInstallKeepsFollowingTheSystemAfterItsFirstCapture` — 同属 macOS 老版本升级迁移标记逻辑，Windows 不需要。
3. `stalePIDOfAnotherProgramDoesNotBlockLaunch` — macOS 为多进程 + PID 文件锁；Windows 为单常驻进程，改用命名 `Mutex` + 命名管道 IPC，进程退出或崩溃时内核自动释放 `Mutex`（单实例唤醒已由 `SingleInstanceSecondLaunchSignalsPrimary` 覆盖）。
4. `convertsDisplayP3ExplicitlyToSRGB` — macOS 依赖 `CGColorSpace.displayP3` 做 `CGImage` ICC 转换；Windows GDI `BitBlt` 直接产出 sRGB 像素，已删除未使用的 `ConvertToSrgbBitmap` 及原仅检查尺寸的占位测试（纯数学 Display P3 → sRGB 矩阵转换保留在 `Pinpoint.Core.Tests`）。
5. `exporterWritesImageRawSessionAndHistoryPrivately` 中的 POSIX `0o700` 权限断言 — Windows 不使用 POSIX 八进制目录权限位，目录默认位于当前用户 `%USERPROFILE%\.pinpoint` 下；其余导出图、原图、会话 JSON 与历史记录写入已由 `ExporterWritesImageRawSessionAndHistory` 覆盖。

## 2. 没有验证的内容

以下项目受限于 GitHub Actions `windows-latest` 云端环境，尚未在真实物理设备或交互环境中验证，不标记为已通过：

1. **真实高缩放屏幕（125%、150%、175%、200%）**：Core 坐标换算已覆盖单元测试，但未在真实高 DPI 显示器上验证窗口像素对齐、放大镜与导出图逐像素一致性。
2. **真实多显示器与混合缩放、负坐标副屏**：已通过模拟双屏的 `SelectionOverlayWindow` 单元测试（`MouseEnter` 切换焦点与 `Enter`/`C` 作用屏幕、`MouseLeave` 清理十字线/放大镜），但未在真实双屏/三屏（含左侧或上方副屏）设备上验证 `SetWindowPos` 定位与跨屏截图。
3. **真实中文输入法（拼音选字）**：已按返工要求从选区和画布移除 `InputMethod.SetPreferredImeState(..., InputMethodState.Off)`，仅保留 `SetIsInputMethodEnabled(false)` 并在输入框忽略 `Key.ImeProcessed`，但云端无真实中文输入法，必须在真机微软拼音/搜狗/微信输入法下验证：从画布点进意见输入框时不会被切回英文，以及 `C`、`1`–`4`、`Enter`、`Esc` 的实际手感。
4. **简体中文离线 OCR（`zh-CN` / `zh-Hans`）**：云端 `windows-latest` Runner 尝试安装 `Language.OCR~~~zh-CN~0.0.1.0` 超过 20 秒超时，中文识别测试在 CI 中标记为 `[SKIP]`；英文识别测试与超 `MaxImageDimension` 缩放识别测试已在云端通过。
5. **拖拽 PNG 到第三方聊天软件/编辑器**：代码中严格使用 `DragDropEffects.Copy`，未在微信、QQ、Slack、Teams 或资源管理器真实拖拽验证。
6. **微软商店（UWP）应用窗口识别**：已实现 `ApplicationFrameHost` 子窗口 PID 解析，未在真实商店应用（如设置、计算器）上实测。
7. **真实重启/重新登录开机自启**：已实现 `HKCU\...\Run` 写入与清理，未做重启验证。
8. **真实系统任务栏浅深色图标与资源管理器重启**：`TaskbarCreated` 与 `NIM_ADD` 重试已通过向隐藏窗口发送消息的单元测试，矢量 `StatusGlyph` 已实现随 `SystemUsesLightTheme` 切换黑白，但未在真实 Windows 11/10 任务栏角落及真实杀掉重启 `explorer.exe` 后目测确认。
9. **全局快捷键冲突真实抢占**：真实 WPF `ContextMenu`（含冲突警告行与展开的最近截图子菜单、`my_sample_app` 下划线显示）已在中英文浅色/深色共 4 张 CI 截图上验证，但未在真机上与微信/QQ 实际抢占热键并测试冲突恢复。
10. **真实系统注销/关机拦截（`SessionEnding`）**：`AppCoordinator.PromptUnsavedEditorOnSessionEnding` 与 `App.OnSessionEnding` 已接入，未在真机触发实际注销/关机确认流程。

## 3. 自行决定

1. **采用 xUnit v3 测试框架**：原生支持 `Assert.Skip(...)` 如实标注缺少中文 OCR 语言包的测试，且不引入额外第三方断言库。
2. **采用 Win32 `Shell_NotifyIconW` + WPF `ContextMenu` 实现托盘**：避免引入 WinForms（`UseWindowsForms`）依赖，保持纯 WPF 单框架。
3. **采用 `WH_KEYBOARD_LL` 钩子处理选区 `Alt+Esc`**：Windows 在 `Alt` 按住时会将 `Alt+Esc` 拦截为系统切窗快捷键，WPF `PreviewKeyDown` 收不到该键；仅在选区激活期间挂载钩子并在 `Dismiss()` 中立即卸载。
4. **使用环境变量支持测试隔离**：`PINPOINT_APPDATA_DIR`、`PINPOINT_HOME_DIR`、`PINPOINT_INSTANCE_ID` 与 `--instance-id`，确保端到端测试不污染用户真实目录与单实例互斥体。
5. **自定义浅深色 `ComboBox`、`ContextMenu`、`MenuItem`、`Separator` 样式**：WPF 默认模板在深色模式下仍使用浅灰底色，因此在 `App.xaml` 补齐了完整模板与主题画刷绑定。
6. **单文件发布时禁用裁剪（`PublishTrimmed=false`）**：按 WPF 官方要求禁用裁剪，使用 `IncludeNativeLibrariesForSelfExtract=true` 确保自包含单文件解压即用。
7. **CI 中为 `Add-WindowsCapability` 添加 20 秒超时**：避免 Windows Update 慢或不可达时卡死整个流水线；超时后继续执行测试并如实将中文 OCR 测试标为 `[SKIP]`。
8. **图库截图分工**：窗口类（选区/编辑/设置）直接渲染窗口内容根元素；托盘菜单则在真实屏幕上打开 `TrayIconController.ContextMenu` 并展开第一条最近截图的子菜单，通过 `ScreenCaptureService.CaptureRegionPhysical` 实拍截取。

## 4. 已知问题

1. **`RenderTargetBitmap` 窗口预览不含原生标题栏**：CI 上传的编辑/设置图库截图仅包含窗口客户区，真实运行时的原生标题栏会随 `DWMWA_USE_IMMERSIVE_DARK_MODE` 切换浅深色。
2. **Windows 自带 `Windows.Media.Ocr` 依赖系统语言包**：若用户机器未安装任何 OCR 语言包（如精简版系统），文字识别将诚实跳过并在设置与工具栏说明原因。
3. **GDI `BitBlt` 对部分硬件加速独占全屏或受 DRM 保护的内容可能返回黑屏或失败**：失败时现已检查返回值并提示截图失败，但当前未引入 `Windows.Graphics.Capture` 备用通道。
4. **WPF `GrowingTextBox` 换行模式**：与 Mac 版一致，普通 `Enter` 结束输入回到画布，暂未单独绑定 `Shift+Enter` 换行。
5. **GitHub Actions Runner Node.js 20 警告**：官方 `actions/checkout@v4`、`actions/setup-dotnet@v4`、`actions/upload-artifact@v4` 当前会在 CI 注释中提示 Node.js 20 弃用迁移，不影响构建结果。
