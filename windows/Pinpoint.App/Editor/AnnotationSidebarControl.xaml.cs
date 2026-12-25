using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Editor;

public partial class AnnotationSidebarControl : UserControl
{
    private readonly Dictionary<Guid, AnnotationCardView> _cards = [];
    private Guid? _lastSelectedId;

    public event Action<Guid>? SelectItem;
    public event Action<Guid, string>? CommentChanged;
    public event Action<Guid>? DeleteItem;
    public event Action<string>? GlobalNoteChanged;
    public event Action? FinishTyping;

    public AnnotationSidebarControl()
    {
        InitializeComponent();
        ApplyLocalization();
        GlobalNoteBox.TextChanged += (_, _) => GlobalNoteChanged?.Invoke(GlobalNoteBox.Text);
        GlobalNoteBox.FinishTyping += () => FinishTyping?.Invoke();
    }

    public void ApplyLocalization()
    {
        EmptyHintText.Text = L.Tr(
            "在截图上点击或拖动来添加批注\n\n1 单点   2 框选   3 箭头   4 打码\n写完意见按 Enter 回到画布\nCtrl+Enter 复制给 AI",
            "Click or drag on the screenshot to annotate\n\n1 Pin   2 Box   3 Arrow   4 Redact\nEnter returns to the canvas\nCtrl+Enter copies for AI");
        GlobalNoteLabel.Text = L.Tr("整体补充说明（可选）", "Overall note (optional)");
        GlobalNoteBox.Placeholder = L.Tr("例如：保持深色模式对比度与现有间距风格", "e.g. Keep the current spacing and contrast");
    }

    public void SetHeader(SourceWindowContext? sourceContext, CaptureGeometry geometry, int redactionCount)
    {
        HeaderText.Text = sourceContext is not null
            ? sourceContext.ShortSummary
            : L.Tr("屏幕区域截图", "Screen area");

        var w = (int)CoordinateMapper.RoundAwayFromZero(geometry.LogicalSize.Width);
        var h = (int)CoordinateMapper.RoundAwayFromZero(geometry.LogicalSize.Height);
        var summary = $"{w}×{h} px · @{geometry.ScaleLabel}";
        if (redactionCount > 0)
        {
            summary += L.Tr($" · {redactionCount} 处打码", $" · {redactionCount} redacted");
        }
        MetaSummaryText.Text = summary;
    }

    public void SetGlobalNote(string note)
    {
        if (GlobalNoteBox.Text != note)
        {
            GlobalNoteBox.Text = note;
        }
    }

    public void UpdateList(
        IReadOnlyList<AnnotationItem> annotations,
        CaptureGeometry geometry,
        Guid? selectedId,
        BadgeColorTheme theme,
        Guid? focusId = null)
    {
        EmptyHintText.Visibility = annotations.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var liveIds = annotations.Select(a => a.Id).ToHashSet();
        var toRemove = _cards.Keys.Where(id => !liveIds.Contains(id)).ToList();
        foreach (var id in toRemove)
        {
            CardsPanel.Children.Remove(_cards[id]);
            _cards.Remove(id);
        }

        for (var i = 0; i < annotations.Count; i++)
        {
            var item = annotations[i];
            if (!_cards.TryGetValue(item.Id, out var card))
            {
                card = new AnnotationCardView(item.Id);
                card.Selected += id => SelectItem?.Invoke(id);
                card.CommentChanged += (id, text) => CommentChanged?.Invoke(id, text);
                card.DeleteClicked += id => DeleteItem?.Invoke(id);
                card.FinishTyping += () => FinishTyping?.Invoke();
                _cards[item.Id] = card;
            }

            if (i >= CardsPanel.Children.Count || !ReferenceEquals(CardsPanel.Children[i], card))
            {
                CardsPanel.Children.Remove(card);
                CardsPanel.Children.Insert(Math.Min(i, CardsPanel.Children.Count), card);
            }

            card.Configure(i + 1, item, geometry, theme, item.Id == selectedId);
        }

        var selectionChanged = selectedId != _lastSelectedId;
        _lastSelectedId = selectedId;

        if (focusId.HasValue && _cards.TryGetValue(focusId.Value, out var focusCard))
        {
            focusCard.BringIntoView();
            focusCard.FocusComment();
        }
        else if (selectionChanged && selectedId.HasValue && _cards.TryGetValue(selectedId.Value, out var selCard))
        {
            selCard.BringIntoView();
        }
    }

    public void RefreshTheme()
    {
        foreach (var card in _cards.Values)
        {
            card.ApplySelectionVisual();
        }
    }

    public void ClearCommentUndo(Guid id)
    {
        if (_cards.TryGetValue(id, out var card))
        {
            card.ClearUndo();
        }
    }
}

internal sealed class AnnotationCardView : Border
{
    public Guid AnnotationId { get; }

    private readonly Border _badgeCircle = new();
    private readonly TextBlock _badgeText = new();
    private readonly TextBlock _kindText = new();
    private readonly Button _deleteBtn = new();
    private readonly GrowingTextBox _commentBox = new();
    private readonly TextBlock _coordsText = new();
    private readonly Border _swatch = new();
    private readonly TextBox _hexText = new();
    private readonly TextBlock _ocrText = new();
    private bool _isSelected;
    private bool _suppressTextChanged;

    public event Action<Guid>? Selected;
    public event Action<Guid, string>? CommentChanged;
    public event Action<Guid>? DeleteClicked;
    public event Action? FinishTyping;

    public AnnotationCardView(Guid id)
    {
        AnnotationId = id;
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(9, 8, 9, 8);
        Margin = new Thickness(0, 0, 0, 8);
        Cursor = Cursors.Hand;

        var stack = new StackPanel();

        // Top row: badge + kind + delete
        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _badgeCircle.Width = 20;
        _badgeCircle.Height = 20;
        _badgeCircle.CornerRadius = new CornerRadius(10);
        _badgeText.Foreground = Brushes.White;
        _badgeText.FontSize = 11;
        _badgeText.FontWeight = FontWeights.Bold;
        _badgeText.HorizontalAlignment = HorizontalAlignment.Center;
        _badgeText.VerticalAlignment = VerticalAlignment.Center;
        _badgeCircle.Child = _badgeText;
        Grid.SetColumn(_badgeCircle, 0);
        topRow.Children.Add(_badgeCircle);

        _kindText.Margin = new Thickness(7, 0, 0, 0);
        _kindText.VerticalAlignment = VerticalAlignment.Center;
        _kindText.FontSize = 11.5;
        _kindText.FontWeight = FontWeights.SemiBold;
        _kindText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        Grid.SetColumn(_kindText, 1);
        topRow.Children.Add(_kindText);

        _deleteBtn.Content = "×";
        _deleteBtn.FontSize = 14;
        _deleteBtn.Width = 22;
        _deleteBtn.Height = 22;
        _deleteBtn.Padding = new Thickness(0, -2, 0, 0);
        _deleteBtn.Background = Brushes.Transparent;
        _deleteBtn.BorderThickness = new Thickness(0);
        _deleteBtn.Cursor = Cursors.Hand;
        _deleteBtn.ToolTip = L.Tr("删除这条批注", "Delete this annotation");
        _deleteBtn.SetResourceReference(Control.ForegroundProperty, "TextSecondaryBrush");
        _deleteBtn.Click += (_, e) =>
        {
            e.Handled = true;
            DeleteClicked?.Invoke(AnnotationId);
        };
        Grid.SetColumn(_deleteBtn, 2);
        topRow.Children.Add(_deleteBtn);
        stack.Children.Add(topRow);

        // Comment box
        _commentBox.Margin = new Thickness(0, 6, 0, 0);
        _commentBox.Placeholder = L.Tr("写下修改意见，如：圆角改为 8px", "What should change? e.g. 8px corners");
        _commentBox.TextChanged += (_, _) =>
        {
            if (!_suppressTextChanged)
            {
                CommentChanged?.Invoke(AnnotationId, _commentBox.Text);
            }
        };
        _commentBox.GotFocus += (_, _) => Selected?.Invoke(AnnotationId);
        _commentBox.FinishTyping += () => FinishTyping?.Invoke();
        stack.Children.Add(_commentBox);

        // Meta row: coords + swatch + hex
        var metaRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _coordsText.FontSize = 11;
        _coordsText.FontFamily = new FontFamily("Consolas, Segoe UI");
        _coordsText.VerticalAlignment = VerticalAlignment.Center;
        _coordsText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        Grid.SetColumn(_coordsText, 0);
        metaRow.Children.Add(_coordsText);

        _swatch.Width = 10;
        _swatch.Height = 10;
        _swatch.CornerRadius = new CornerRadius(2.5);
        _swatch.BorderThickness = new Thickness(0.5);
        _swatch.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        _swatch.Margin = new Thickness(6, 0, 4, 0);
        _swatch.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_swatch, 1);
        metaRow.Children.Add(_swatch);

        _hexText.IsReadOnly = true;
        _hexText.BorderThickness = new Thickness(0);
        _hexText.Background = Brushes.Transparent;
        _hexText.Padding = new Thickness(0);
        _hexText.FontSize = 11;
        _hexText.FontFamily = new FontFamily("Consolas, Segoe UI");
        _hexText.FontWeight = FontWeights.Medium;
        _hexText.VerticalAlignment = VerticalAlignment.Center;
        _hexText.ToolTip = L.Tr("采样点的 sRGB 色值，可选中复制", "sRGB color at the sampled point. Select to copy");
        _hexText.SetResourceReference(Control.ForegroundProperty, "TextSecondaryBrush");
        Grid.SetColumn(_hexText, 2);
        metaRow.Children.Add(_hexText);
        stack.Children.Add(metaRow);

        // OCR line
        _ocrText.Margin = new Thickness(0, 4, 0, 0);
        _ocrText.FontSize = 11;
        _ocrText.TextTrimming = TextTrimming.CharacterEllipsis;
        _ocrText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        stack.Children.Add(_ocrText);

        Child = stack;
        MouseLeftButtonDown += (_, _) => Selected?.Invoke(AnnotationId);
        ApplySelectionVisual();
    }

    public void Configure(int number, AnnotationItem item, CaptureGeometry geometry, BadgeColorTheme theme, bool isSelected)
    {
        var (r, g, b) = theme.RgbBytes();
        _badgeCircle.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
        _badgeText.Text = number.ToString(CultureInfo.InvariantCulture);
        _badgeText.FontSize = number >= 10 ? 9.5 : 11;
        _kindText.Text = $"{item.Kind.DisplayName()} #{number}";

        if (_commentBox.Text != item.Comment && !_commentBox.IsKeyboardFocused)
        {
            _suppressTextChanged = true;
            _commentBox.Text = item.Comment;
            _suppressTextChanged = false;
        }

        switch (item.Kind)
        {
            case AnnotationKind.Pin:
                var pp = CoordinateMapper.RelativePercent(item.Point, geometry.LogicalSize);
                _coordsText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "({0}, {1}) · {2:0}%, {3:0}%",
                    (int)CoordinateMapper.RoundAwayFromZero(item.Point.X),
                    (int)CoordinateMapper.RoundAwayFromZero(item.Point.Y),
                    pp.XPercent,
                    pp.YPercent);
                break;
            case AnnotationKind.Box:
                var rect = item.Rect;
                _coordsText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "({0}, {1}) · {2}×{3} px",
                    (int)CoordinateMapper.RoundAwayFromZero(rect.MinX),
                    (int)CoordinateMapper.RoundAwayFromZero(rect.MinY),
                    (int)CoordinateMapper.RoundAwayFromZero(rect.Width),
                    (int)CoordinateMapper.RoundAwayFromZero(rect.Height));
                break;
            case AnnotationKind.Arrow:
                var ap = CoordinateMapper.RelativePercent(item.Point, geometry.LogicalSize);
                _coordsText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "→ ({0}, {1}) · {2:0}%, {3:0}%",
                    (int)CoordinateMapper.RoundAwayFromZero(item.Point.X),
                    (int)CoordinateMapper.RoundAwayFromZero(item.Point.Y),
                    ap.XPercent,
                    ap.YPercent);
                break;
        }

        if (item.SrgbColor is { } c)
        {
            _swatch.Visibility = Visibility.Visible;
            _swatch.Background = new SolidColorBrush(Color.FromRgb(c.Red, c.Green, c.Blue));
            _hexText.Visibility = Visibility.Visible;
            _hexText.Text = c.Hex;
        }
        else
        {
            _swatch.Visibility = Visibility.Collapsed;
            _hexText.Visibility = Visibility.Collapsed;
        }

        var ocr = item.OcrText?.Trim();
        if (!string.IsNullOrEmpty(ocr))
        {
            _ocrText.Visibility = Visibility.Visible;
            _ocrText.Text = L.Tr($"附近文字「{ocr}」", $"Text: “{ocr}”");
            _ocrText.ToolTip = ocr;
        }
        else
        {
            _ocrText.Visibility = Visibility.Collapsed;
        }

        _isSelected = isSelected;
        ApplySelectionVisual();
    }

    public void ApplySelectionVisual()
    {
        BorderThickness = new Thickness(_isSelected ? 1.5 : 1);
        SetResourceReference(Border.BorderBrushProperty, _isSelected ? "AccentBrush" : "CardBorderBrush");
        SetResourceReference(Border.BackgroundProperty, _isSelected ? "SelectedCardBgBrush" : "CardSubtleBgBrush");
    }

    public void FocusComment()
    {
        Dispatcher.BeginInvoke(() =>
        {
            _commentBox.Focus();
            Keyboard.Focus(_commentBox);
            _commentBox.CaretIndex = _commentBox.Text.Length;
        });
    }

    public void ClearUndo()
    {
        _commentBox.IsUndoEnabled = false;
        _commentBox.IsUndoEnabled = true;
    }
}
