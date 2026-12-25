using System.Windows;
using Pinpoint.Core;

namespace Pinpoint.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SubtitleText.Text = $"{CoreInfo.ProductName} · Skeleton build";
    }
}
