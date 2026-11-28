using System.Windows;
using SafeRestorer.App.Infrastructure;

namespace SafeRestorer.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }
}
