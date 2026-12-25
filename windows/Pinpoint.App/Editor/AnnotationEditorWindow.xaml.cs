using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinpoint.App.Capture;
using Pinpoint.App.Export;
using Pinpoint.App.Themes;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Pinpoint.Core.OCR;

namespace Pinpoint.App.Editor;

public partial class AnnotationEditorWindow : Window
{
    private readonly PixelBuffer _basePixels;
    private readonly PinpointConfigStore _configStore;
    private readonly CaptureStorage _storage;
    private readonly PinpointConfig _config;
    private readonly AnnotationCanvasControl _canvas;
    private readonly UndoRedoStack<AnnotationSnapshot> _undoStack = new(capacity: 60);
    private readonly Action<bool> _onThemeChanged;

    private AnnotationDocument _document;
    private AnnotationDocument _savedDocument;
    private List<OCRTextBlock>? _ocrBlocks;
    private Guid? _selectedId;
    private (Guid Id, DateTime Timestamp)? _lastNudge;
    private DispatcherTimer? _statusTimer;
    private bool _allowCloseWithoutPrompt;
    private bool _didClose;
    private bool _isAskingToDiscard;
    private ConfirmDiscardDialog? _discardDialog;
    private bool _isExporting;
    private string? _savedFilePath;
    private bool _hasExported;
    private byte[]? _rawPng;

    /// <summary>Hooked for full PNG rendering &amp; export (defaults to CaptureExporter).</summary>
    public Func<PixelBuffer, AnnotationDocument, string, bool>? ExportHandler { get; set; }
    /// <summary>Hooked for Copy Image Only (defaults to AnnotationRenderer + ClipboardService).</summary>
    public Func<PixelBuffer, AnnotationDocument, bool>? CopyImageHandler { get; set; }
    /// <summary>Hooked in Step 7 for Windows.Media.Ocr.</summary>
    public Func<PixelBuffer, SizeD, Task<(List<OCRTextBlock> Blocks, string? UnavailableReason)>>? OcrHandler { get; set; }
    /// <summary>Prompts user whether to discard unsaved annotations; returns true to discard, false to keep editing.</summary>
    public Func<AnnotationEditorWindow, bool>? ConfirmDiscardPrompt { get; set; }
    /// <summary>Optional hook for save failure notification (defaults to MessageBox.Show).</summary>
    public Action<string>? SaveFailureNotifier { get; set; }

    public event Action? Finished;

    public AnnotationEditorWindow(
        PixelBuffer basePixels,
        AnnotationDocument document,
        PinpointConfigStore configStore,
        CaptureStorage storage)
    {
        _basePixels = basePixels;
        _document = document.CloneDeep();
        _savedDocument = document.CloneDeep();
        _configStore = configStore;
        _storage = storage;
        _config = configStore.loadOrDefault();

        InitializeComponent();

        _canvas = new AnnotationCanvasControl(basePixels, document.Geometry, document.BadgeTheme);
        CanvasHost.Children.Add(_canvas);
        ThumbnailChip.SetThumbnail(CapturedDisplay.CreateFrozenBitmap(basePixels));

        ExportHandler = DefaultExport;
        CopyImageHandler = DefaultCopyImage;

        _onThemeChanged = _ =>
        {
            ThemeManager.ApplyWindowTitleBarTheme(this);
            Sidebar.RefreshTheme();
        };

        SourceInitialized += (_, _) => ThemeManager.ApplyWindowTitleBarTheme(this);
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged += _onThemeChanged;
            _canvas.Focus();
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= _onThemeChanged;
        Closing += OnWindowClosing;
        Closed += (_, _) =>
        {
            _didClose = true;
            Finished?.Invoke();
        };

        ApplyWindowSizeForCapture(document.Geometry.LogicalSize);
        ApplyLocalization();
        WireCallbacks();
        SyncAllUI();
    }

    internal void AddAnnotationForTest(AnnotationItem item)
    {
        _document = _document with { Annotations = [.. _document.Annotations, item] };
        _selectedId = item.Id;
        SyncAllUI();
    }

    internal AnnotationDocument CurrentDocumentForTest => _document;

    /// <summary>Seeds sample annotations &amp; OCR status for deterministic CI gallery screenshots.</summary>
    public void SeedPreviewState(IEnumerable<AnnotationItem> annotations, IEnumerable<RedactionRegion> redactions, string globalNote = "", string ocrStatus = "")
    {
        _document = _document with
        {
            Annotations = [.. annotations],
            Redactions = [.. redactions],
            GlobalNote = globalNote
        };
        _savedDocument = _document.CloneDeep();
        _selectedId = _document.Annotations.Count >= 2 ? _document.Annotations[1].Id : _document.Annotations.FirstOrDefault()?.Id;
        OcrStatusText.Text = ocrStatus;
        SyncAllUI();
    }

    private void ApplyWindowSizeForCapture(SizeD logicalSize)
    {
        const double sidebarWidth = 310;
        var work = SystemParameters.WorkArea;
        var maxW = work.Width * 0.88;
        var maxH = work.Height * 0.86;

        var desiredCanvasW = Math.Max(520, Math.Min(logicalSize.Width + 48, maxW - sidebarWidth));
        var desiredCanvasH = Math.Max(380, Math.Min(logicalSize.Height + 48, maxH - 110));

        Width = Math.Max(840, Math.Min(desiredCanvasW + sidebarWidth, maxW));
        Height = Math.Max(460, Math.Min(desiredCanvasH + 110, maxH));
    }

    public void ApplyLocalization()
    {
        Title = "Pinpoint";
        PinToolLabel.Text = EditorTool.Pin.DisplayName();
        BoxToolLabel.Text = EditorTool.Box.DisplayName();
        ArrowToolLabel.Text = EditorTool.Arrow.DisplayName();
        MosaicToolLabel.Text = EditorTool.Mosaic.DisplayName();
        PinToolBtn.ToolTip = $"{EditorTool.Pin.DisplayName()} (1)";
        BoxToolBtn.ToolTip = $"{EditorTool.Box.DisplayName()} (2)";
        ArrowToolBtn.ToolTip = $"{EditorTool.Arrow.DisplayName()} (3)";
        MosaicToolBtn.ToolTip = $"{EditorTool.Mosaic.DisplayName()} (4)";

        UndoBtn.ToolTip = L.Tr("撤销 (Ctrl+Z)", "Undo (Ctrl+Z)");
        RedoBtn.ToolTip = L.Tr("重做 (Ctrl+Shift+Z / Ctrl+Y)", "Redo (Ctrl+Shift+Z / Ctrl+Y)");
        DeleteBtn.ToolTip = L.Tr("删除选中的标注或打码 (Delete)", "Delete the selected annotation or redaction (Delete)");
        ClearBtn.ToolTip = L.Tr("清空全部标注", "Remove all annotations");

        CopyImageBtn.Content = L.Tr("仅复制图片", "Copy Image");
        CopyTextBtn.Content = L.Tr("仅复制文本", "Copy Text");
        CancelBtn.Content = L.Tr("取消", "Cancel");
        CopyForAIBtn.Content = L.Tr("复制给 AI  Ctrl+Enter", "Copy for AI  Ctrl+Enter");

        Sidebar.ApplyLocalization();
        ThumbnailChip.ApplyLocalization();
    }

    private void WireCallbacks()
    {
        _canvas.AnnotationCreated += item =>
        {
            RecordUndoSnapshot();
            _document = _document with { Annotations = [.. _document.Annotations, item] };
            _selectedId = item.Id;
            RefreshMetadata();
            SyncAllUI(focusId: item.Id);
            Sidebar.ClearCommentUndo(item.Id);
        };

        _canvas.RedactionCreated += region =>
        {
            RecordUndoSnapshot();
            _document = _document with { Redactions = [.. _document.Redactions, region] };
            RefreshMetadata();
            SyncAllUI();
            ShowTemporaryStatus(L.Tr("已打码，导出图和指令里都不会出现这里的内容", "Redacted in both the image and the instructions"));
        };

        _canvas.AnnotationSelected += id =>
        {
            if (_selectedId == id) return;
            _selectedId = id;
            SyncAllUI();
        };

        _canvas.RedactionSelected += _ => UpdateToolbarButtons();
        _canvas.WillChangeAnnotation += RecordUndoSnapshot;
        _canvas.DidChangeAnnotation += CommitGeometryChange;

        _canvas.ZoomChanged += zoom =>
        {
            var pct = (int)CoordinateMapper.RoundAwayFromZero(zoom * 100);
            ShowTemporaryStatus(zoom > 1
                ? L.Tr($"{pct}%  ·  Ctrl+0 适合窗口", $"{pct}%  ·  Ctrl+0 to fit")
                : L.Tr("适合窗口", "Fit to window"));
        };

        Sidebar.SelectItem += id =>
        {
            if (_selectedId == id) return;
            _selectedId = id;
            SyncAllUI();
        };

        Sidebar.CommentChanged += (id, text) =>
        {
            var idx = _document.Annotations.FindIndex(a => a.Id == id);
            if (idx < 0) return;
            var list = _document.Annotations.ToList();
            list[idx] = list[idx] with { Comment = text };
            _document = _document with { Annotations = list };
        };

        Sidebar.DeleteItem += DeleteAnnotation;

        Sidebar.GlobalNoteChanged += text =>
        {
            _document = _document with { GlobalNote = text };
        };

        Sidebar.FinishTyping += () =>
        {
            _canvas.Focus();
            Keyboard.Focus(_canvas);
        };

        ThumbnailChip.PrepareFilePath = ExportForDragging;
    }

    public void BeginOcrIfEnabled()
    {
        if (!_config.EnableAutoOCR || OcrHandler is null)
        {
            return;
        }
        OcrSpinner.Visibility = Visibility.Visible;
        OcrStatusText.Text = L.Tr("正在识别文字…", "Recognizing text…");
        var handler = OcrHandler;
        var logicalSize = _document.Geometry.LogicalSize;

        _ = Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var (blocks, unavailableReason) = await handler(_basePixels, logicalSize);
                OcrSpinner.Visibility = Visibility.Collapsed;
                if (!string.IsNullOrEmpty(unavailableReason))
                {
                    OcrStatusText.Text = unavailableReason;
                    return;
                }
                _ocrBlocks = blocks;
                OcrStatusText.Text = blocks.Count == 0
                    ? ""
                    : L.Tr($"已识别 {blocks.Count} 处文字", $"Text found: {blocks.Count}");

                var before = _document.Annotations;
                RefreshMetadata();
                if (!before.SequenceEqual(_document.Annotations))
                {
                    SyncAllUI();
                }
            }
            catch
            {
                OcrSpinner.Visibility = Visibility.Collapsed;
                OcrStatusText.Text = "";
            }
        });
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Never intercept IME composition keys (e.g. pressing Enter/Esc while choosing pinyin candidates).
        if (e.Key == Key.ImeProcessed)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt | ModifierKeys.Windows);

        // Ctrl+Enter: Copy for AI anywhere in the editor
        if (mods == ModifierKeys.Control && key == Key.Enter)
        {
            e.Handled = true;
            CopyInstructions(closeWhenDone: _config.CloseAfterCopyForAI);
            return;
        }

        // Ctrl + =/+/-/0 zoom shortcuts
        if ((mods & ~ModifierKeys.Shift) == ModifierKeys.Control)
        {
            if (key is Key.OemPlus or Key.Add)
            {
                e.Handled = true;
                _canvas.ZoomIn();
                return;
            }
            if (key is Key.OemMinus or Key.Subtract)
            {
                e.Handled = true;
                _canvas.ZoomOut();
                return;
            }
            if (key is Key.D0 or Key.NumPad0)
            {
                e.Handled = true;
                _canvas.ZoomToFit();
                return;
            }
        }

        var focusedTextBox = Keyboard.FocusedElement as TextBox;
        var isUndo = mods == ModifierKeys.Control && key == Key.Z;
        var isRedo = (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z)
                     || (mods == ModifierKeys.Control && key == Key.Y);

        if (isUndo)
        {
            if (focusedTextBox is null || !focusedTextBox.CanUndo)
            {
                e.Handled = true;
                PerformUndo();
                return;
            }
        }
        else if (isRedo)
        {
            if (focusedTextBox is null || !focusedTextBox.CanRedo)
            {
                e.Handled = true;
                PerformRedo();
                return;
            }
        }

        if (focusedTextBox is null && mods == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.D1: e.Handled = true; SelectTool(EditorTool.Pin); return;
                case Key.D2: e.Handled = true; SelectTool(EditorTool.Box); return;
                case Key.D3: e.Handled = true; SelectTool(EditorTool.Arrow); return;
                case Key.D4: e.Handled = true; SelectTool(EditorTool.Mosaic); return;
                case Key.Delete:
                case Key.Back:
                    e.Handled = true;
                    DeleteSelected();
                    return;
                case Key.Escape:
                    e.Handled = true;
                    if (!_canvas.CancelActiveDrag())
                    {
                        CloseAfterConfirmation();
                    }
                    return;
            }
        }

        if (focusedTextBox is null && _selectedId.HasValue && (mods == ModifierKeys.None || mods == ModifierKeys.Shift))
        {
            var step = mods == ModifierKeys.Shift ? 10.0 : 1.0;
            VectorD? nudge = key switch
            {
                Key.Left => new VectorD(-step, 0),
                Key.Right => new VectorD(step, 0),
                Key.Up => new VectorD(0, -step),
                Key.Down => new VectorD(0, step),
                _ => null
            };
            if (nudge.HasValue)
            {
                e.Handled = true;
                NudgeSelected(nudge.Value);
                return;
            }
        }

        base.OnPreviewKeyDown(e);
    }

    private void SelectTool(EditorTool tool)
    {
        _canvas.ActiveTool = tool;
        PinToolBtn.IsChecked = tool == EditorTool.Pin;
        BoxToolBtn.IsChecked = tool == EditorTool.Box;
        ArrowToolBtn.IsChecked = tool == EditorTool.Arrow;
        MosaicToolBtn.IsChecked = tool == EditorTool.Mosaic;
    }

    private void OnToolButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out var raw))
        {
            _canvas.ActiveTool = (EditorTool)raw;
            _canvas.Focus();
        }
    }

    private AnnotationSnapshot CurrentSnapshot => new(_document.Annotations, _document.Redactions);

    private void RecordUndoSnapshot()
    {
        _undoStack.RecordBeforeMutation(CurrentSnapshot);
        _lastNudge = null;
        UpdateToolbarButtons();
    }

    private void RefreshMetadata()
    {
        _canvas.Redactions = _document.Redactions;
        var items = OCRMatcher.RefreshText(_document.Annotations, _ocrBlocks, _document.Redactions);
        for (var i = 0; i < items.Count; i++)
        {
            var color = ColorSampler.SampleSrgb(_canvas.VisiblePixels, items[i].SamplePoint, _document.Geometry);
            items[i] = items[i] with { SrgbColor = color };
        }
        _document = _document with { Annotations = items };
    }

    private void CommitGeometryChange(AnnotationItem item)
    {
        var idx = _document.Annotations.FindIndex(a => a.Id == item.Id);
        if (idx < 0) return;
        var list = _document.Annotations.ToList();
        list[idx] = item with { Comment = list[idx].Comment, OcrText = null };
        _document = _document with { Annotations = list };
        RefreshMetadata();
        SyncAllUI();
    }

    private void NudgeSelected(VectorD delta)
    {
        if (!_selectedId.HasValue) return;
        var item = _document.Annotations.FirstOrDefault(a => a.Id == _selectedId.Value);
        if (item is null) return;
        var moved = item.Moved(delta, _document.Geometry.LogicalSize);
        if (moved == item) return;

        var now = DateTime.UtcNow;
        if (_lastNudge?.Id != item.Id || (now - _lastNudge.Value.Timestamp).TotalSeconds > 1.0)
        {
            RecordUndoSnapshot();
        }
        CommitGeometryChange(moved);
        _lastNudge = (item.Id, now);
    }

    private void PerformUndo()
    {
        if (_undoStack.TryUndo(CurrentSnapshot, out var prev))
        {
            Restore(prev);
        }
    }

    private void PerformRedo()
    {
        if (_undoStack.TryRedo(CurrentSnapshot, out var next))
        {
            Restore(next);
        }
    }

    private void Restore(AnnotationSnapshot snapshot)
    {
        var merged = snapshot.KeepingComments(_document.Annotations);
        _document = _document with
        {
            Annotations = merged.Annotations,
            Redactions = merged.Redactions
        };
        _lastNudge = null;
        if (_selectedId.HasValue && !merged.Annotations.Any(a => a.Id == _selectedId.Value))
        {
            _selectedId = merged.Annotations.LastOrDefault()?.Id;
        }
        RefreshMetadata();
        SyncAllUI();
        if (Keyboard.FocusedElement is not TextBox)
        {
            _canvas.Focus();
        }
    }

    private void DeleteAnnotation(Guid id)
    {
        var idx = _document.Annotations.FindIndex(a => a.Id == id);
        if (idx < 0) return;
        RecordUndoSnapshot();
        var list = _document.Annotations.ToList();
        list.RemoveAt(idx);
        _document = _document with { Annotations = list };
        if (_selectedId == id)
        {
            _selectedId = list.LastOrDefault()?.Id;
        }
        SyncAllUI();
        _canvas.Focus();
    }

    private void DeleteSelected()
    {
        if (_canvas.SelectedRedactionId is { } rid)
        {
            RecordUndoSnapshot();
            _document = _document with { Redactions = _document.Redactions.Where(r => r.Id != rid).ToList() };
            RefreshMetadata();
            SyncAllUI();
        }
        else if (_selectedId is { } id)
        {
            DeleteAnnotation(id);
        }
    }

    private void SyncAllUI(Guid? focusId = null)
    {
        _canvas.Annotations = _document.Annotations;
        _canvas.Redactions = _document.Redactions;
        _canvas.SelectedAnnotationId = _selectedId;
        _canvas.BadgeTheme = _document.BadgeTheme;

        Sidebar.SetHeader(_document.SourceContext, _document.Geometry, _document.Redactions.Count);
        Sidebar.SetGlobalNote(_document.GlobalNote);
        Sidebar.UpdateList(_document.Annotations, _document.Geometry, _selectedId, _document.BadgeTheme, focusId);
        UpdateToolbarButtons();
    }

    private void UpdateToolbarButtons()
    {
        UndoBtn.IsEnabled = _undoStack.CanUndo;
        RedoBtn.IsEnabled = _undoStack.CanRedo;
        DeleteBtn.IsEnabled = _selectedId.HasValue || _canvas.SelectedRedactionId.HasValue;
        ClearBtn.IsEnabled = _document.Annotations.Count > 0 || _document.Redactions.Count > 0;
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => PerformUndo();
    private void OnRedoClick(object sender, RoutedEventArgs e) => PerformRedo();
    private void OnDeleteClick(object sender, RoutedEventArgs e) => DeleteSelected();

    private void OnClearAllClick(object sender, RoutedEventArgs e)
    {
        if (_document.Annotations.Count == 0 && _document.Redactions.Count == 0) return;
        RecordUndoSnapshot();
        _document = _document with { Annotations = [], Redactions = [] };
        _selectedId = null;
        RefreshMetadata();
        SyncAllUI();
        ShowTemporaryStatus(L.Tr("已清空，Ctrl+Z 可恢复", "Cleared. Ctrl+Z to restore"));
    }

    private bool DefaultExport(PixelBuffer pixels, AnnotationDocument doc, string targetPath)
    {
        var exporter = new CaptureExporter(_storage, _config.MaxRecentHistoryCount, _config.AutoCleanupPolicy);
        var result = exporter.Export(pixels, doc, targetPath, _rawPng);
        _document = _document with { ImagePath = result.Document.ImagePath, RawImagePath = result.Document.RawImagePath };
        _rawPng = null;
        ThumbnailChip.SetThumbnail(CapturedDisplay.CreateFrozenBitmap(result.RenderedPixels));
        return true;
    }

    private bool DefaultCopyImage(PixelBuffer pixels, AnnotationDocument doc)
    {
        var rendered = Rendering.AnnotationRenderer.Render(pixels, doc);
        var png = Rendering.AnnotationRenderer.EncodePng(rendered);
        var bmp = CapturedDisplay.CreateFrozenBitmap(rendered);
        return ClipboardService.TrySetPngImage(png, bmp);
    }

    private void OnCopyImageOnlyClick(object sender, RoutedEventArgs e)
    {
        if (CopyImageHandler is null)
        {
            ShowTemporaryStatus(L.Tr("复制图片功能将在渲染模块完成后启用", "Image copy will be enabled in the next step"));
            return;
        }
        var ok = CopyImageHandler(_basePixels, _document);
        ShowTemporaryStatus(ok
            ? L.Tr("已复制标注图", "Image copied")
            : L.Tr("复制图片失败，剪贴板可能被其他程序占用", "Failed to copy image; clipboard may be busy"));
    }

    private void OnCopyTextOnlyClick(object sender, RoutedEventArgs e) => CopyInstructions(closeWhenDone: false);
    private void OnCopyForAIClick(object sender, RoutedEventArgs e) => CopyInstructions(closeWhenDone: _config.CloseAfterCopyForAI);
    private void OnCancelClick(object sender, RoutedEventArgs e) => CloseAfterConfirmation();

    private string ReserveFilePath()
    {
        _savedFilePath ??= _storage.NextCaptureFilePath(_document.CreatedAt);
        return _savedFilePath;
    }

    private void CopyInstructions(bool closeWhenDone)
    {
        if (_isExporting) return;
        _canvas.Focus();
        var path = ReserveFilePath();
        _document = _document with { ImagePath = path };

        var md = MarkdownPromptGenerator.Generate(_document);
        if (!ClipboardService.TrySetText(md, out var seq))
        {
            MessageBox.Show(
                this,
                L.Tr("无法写入剪贴板，可能正被其他程序占用。批注窗口未关闭，请重试。", "Could not write to the clipboard because another app is using it. Your annotations are kept open—please try again."),
                "Pinpoint",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (ExportHandler is not null && !(_hasExported && MatchesSavedDocument))
        {
            _isExporting = true;
            var ok = false;
            try
            {
                ok = ExportHandler(_basePixels, _document, path);
            }
            catch
            {
                ok = false;
            }
            _isExporting = false;

            if (!ok)
            {
                // Roll back clipboard ONLY if it still contains what we wrote.
                ClipboardService.ClearIfUnchanged(seq);
                PresentSaveFailure();
                return;
            }

            _hasExported = true;
            _savedDocument = _document.CloneDeep();
        }

        if (closeWhenDone)
        {
            _allowCloseWithoutPrompt = true;
            Close();
        }
        else
        {
            ShowTemporaryStatus(L.Tr("已复制修改指令，截图已保存", "Instructions copied, image saved"));
        }
    }

    private void PresentSaveFailure(string? detail = null)
    {
        var message = L.Tr(
            $"截图没有保存成功，请检查保存目录是否可写：\n{_storage.CapturesDirectory}",
            $"The screenshot could not be saved. Check that this folder is writable:\n{_storage.CapturesDirectory}");
        if (!string.IsNullOrWhiteSpace(detail))
        {
            message += $"\n\n{detail}";
        }
        if (SaveFailureNotifier is not null)
        {
            SaveFailureNotifier(message);
        }
        else
        {
            MessageBox.Show(this, message, "Pinpoint", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string? ExportForDragging()
    {
        if (_isExporting || ExportHandler is null) return null;
        var path = ReserveFilePath();
        if (_hasExported && MatchesSavedDocument) return path;
        _document = _document with { ImagePath = path };
        _isExporting = true;
        var ok = false;
        string? detail = null;
        try
        {
            ok = ExportHandler(_basePixels, _document, path);
        }
        catch (Exception ex)
        {
            ok = false;
            detail = ex.Message;
        }
        finally
        {
            _isExporting = false;
        }
        if (!ok)
        {
            ShowTemporaryStatus(L.Tr("导出失败，无法拖出图片", "Export failed"));
            PresentSaveFailure(detail);
            return null;
        }
        _hasExported = true;
        _savedDocument = _document.CloneDeep();
        return path;
    }

    public bool HasUnsavedWork
    {
        get
        {
            var isEmpty = _document.Annotations.Count == 0
                          && _document.Redactions.Count == 0
                          && string.IsNullOrEmpty(_document.GlobalNote);
            if (isEmpty) return false;

            static List<AnnotationItem> Plain(IEnumerable<AnnotationItem> items)
                => items.Select(i => i with { SrgbColor = null, OcrText = null }).ToList();

            return !Plain(_document.Annotations).SequenceEqual(Plain(_savedDocument.Annotations))
                   || !_document.Redactions.SequenceEqual(_savedDocument.Redactions)
                   || _document.GlobalNote != _savedDocument.GlobalNote;
        }
    }

    private bool MatchesSavedDocument
        => _document.Annotations.SequenceEqual(_savedDocument.Annotations)
           && _document.Redactions.SequenceEqual(_savedDocument.Redactions)
           && _document.GlobalNote == _savedDocument.GlobalNote;

    public void CloseAfterConfirmation()
    {
        RequestCloseWithConfirmation();
    }

    public bool RequestCloseWithConfirmation()
    {
        if (_didClose)
        {
            return true;
        }
        // The tray menu and sign-out can ask again while the dialog is open. WPF throws if Close() is
        // called on a window that is already closing, so the dialog on screen keeps the decision.
        if (_isExporting || _isAskingToDiscard)
        {
            return false;
        }
        Close();
        return _didClose;
    }

    /// <summary>Activates the editor, or the discard dialog when it is waiting for an answer.</summary>
    public void BringToFront()
    {
        if (_discardDialog is not null)
        {
            _discardDialog.Activate();
        }
        else
        {
            Activate();
        }
    }

    private static bool ShowDefaultDiscardDialog(AnnotationEditorWindow owner)
    {
        var dialog = new ConfirmDiscardDialog { Owner = owner };
        owner._discardDialog = dialog;
        try
        {
            return dialog.ShowDialog() == true;
        }
        finally
        {
            owner._discardDialog = null;
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_allowCloseWithoutPrompt)
        {
            return;
        }
        if (_isExporting)
        {
            e.Cancel = true;
            return;
        }
        if (!HasUnsavedWork)
        {
            return;
        }

        // Ask synchronously inside Closing and NEVER call Close() re-entrantly.
        bool discard;
        _isAskingToDiscard = true;
        try
        {
            discard = (ConfirmDiscardPrompt ?? ShowDefaultDiscardDialog)(this);
        }
        finally
        {
            _isAskingToDiscard = false;
        }
        if (discard)
        {
            _allowCloseWithoutPrompt = true;
        }
        else
        {
            e.Cancel = true;
        }
    }

    private void ShowTemporaryStatus(string message)
    {
        StatusText.Text = message;
        _statusTimer?.Stop();
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            if (StatusText.Text == message)
            {
                StatusText.Text = "";
            }
        };
        _statusTimer.Start();
    }
}

internal static class PinpointConfigStoreExtensions
{
    public static PinpointConfig loadOrDefault(this PinpointConfigStore store)
    {
        try { return store.Load(); }
        catch { return new PinpointConfig(); }
    }
}
