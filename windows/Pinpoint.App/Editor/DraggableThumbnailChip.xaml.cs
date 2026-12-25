using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Editor;

public partial class DraggableThumbnailChip : UserControl
{
    private Point? _dragStart;
    public Func<string?>? PrepareFilePath { get; set; }

    public DraggableThumbnailChip()
    {
        InitializeComponent();
        LabelText.Text = L.Tr("拖出 PNG", "Drag PNG");
        ToolTip = L.Tr("拖动到聊天软件、文件夹或编辑器中（仅复制）", "Drag to a chat app, folder, or editor (copy only)");
    }

    public void ApplyLocalization()
    {
        LabelText.Text = L.Tr("拖出 PNG", "Drag PNG");
        ToolTip = L.Tr("拖动到聊天软件、文件夹或编辑器中（仅复制）", "Drag to a chat app, folder, or editor (copy only)");
    }

    public void SetThumbnail(BitmapSource image)
    {
        ThumbnailImage.Source = image;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _dragStart = e.GetPosition(this);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragStart is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var pos = e.GetPosition(this);
        var dx = Math.Abs(pos.X - _dragStart.Value.X);
        var dy = Math.Abs(pos.Y - _dragStart.Value.Y);
        if (dx < SystemParameters.MinimumHorizontalDragDistance && dy < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragStart = null;
        var filePath = PrepareFilePath?.Invoke();
        if (string.IsNullOrEmpty(filePath))
        {
            return;
        }

        var data = new DataObject(DataFormats.FileDrop, new[] { filePath });
        // STRICTLY Copy only: allowing Move lets File Explorer relocate the original file.
        DragDrop.DoDragDrop(this, data, DragDropEffects.Copy);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragStart = null;
    }
}
