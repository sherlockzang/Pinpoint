using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Pinpoint.App.Editor;

/// <summary>
/// Multi-line wrapping TextBox that grows with its content up to MaxLines, keeps IME enabled,
/// and raises FinishTyping on plain Enter/Esc (ignoring Key.ImeProcessed while composing).
/// </summary>
public sealed class GrowingTextBox : TextBox
{
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder),
        typeof(string),
        typeof(GrowingTextBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public int? MaximumLines { get; set; }
    public event Action? FinishTyping;

    public GrowingTextBox()
    {
        TextWrapping = TextWrapping.Wrap;
        AcceptsReturn = false;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Padding = new Thickness(8, 5, 8, 5);
        MinHeight = 28;
        FontSize = 12;
        InputMethod.SetIsInputMethodEnabled(this, true);
        InputMethod.SetPreferredImeState(this, InputMethodState.DoNotCare);

        TextChanged += (_, _) => UpdateMaxHeight();
        Loaded += (_, _) => UpdateMaxHeight();
    }

    private void UpdateMaxHeight()
    {
        if (MaximumLines is { } maxLines)
        {
            var lineHeight = Math.Max(16.0, FontSize * 1.45);
            MaxHeight = lineHeight * maxLines + Padding.Top + Padding.Bottom + 4;
        }
        else
        {
            MaxHeight = double.PositiveInfinity;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Never intercept IME composition keys (e.g. pressing Enter/Esc to commit/cancel pinyin).
        if (e.Key == Key.ImeProcessed)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;

        if (key == Key.Enter && mods == ModifierKeys.None)
        {
            e.Handled = true;
            FinishTyping?.Invoke();
            return;
        }
        if (key == Key.Escape && mods == ModifierKeys.None)
        {
            e.Handled = true;
            FinishTyping?.Invoke();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnGotFocus(RoutedEventArgs e)
    {
        base.OnGotFocus(e);
        // Note: placeholder redraw is handled by template trigger.
    }
}
