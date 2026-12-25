using System.Windows;
using Pinpoint.App.Themes;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Editor;

public partial class ConfirmDiscardDialog : Window
{
    public ConfirmDiscardDialog()
    {
        InitializeComponent();
        Title = "Pinpoint";
        TitleText.Text = L.Tr("放弃这次批注？", "Discard these annotations?");
        MessageText.Text = L.Tr(
            "这些批注还没有复制或导出，关闭后无法找回。",
            "They have not been copied or exported, and cannot be recovered after closing.");
        KeepEditingBtn.Content = L.Tr("继续编辑", "Keep Editing");
        DiscardBtn.Content = L.Tr("放弃", "Discard");
        SourceInitialized += (_, _) => ThemeManager.ApplyWindowTitleBarTheme(this);
        Loaded += (_, _) => KeepEditingBtn.Focus();
    }

    private void OnKeepEditingClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void OnDiscardClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
