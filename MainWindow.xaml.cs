using System.Windows;
using System.Windows.Input;
using AstroneerTrainer.ViewModels;

namespace AstroneerTrainer;

public partial class MainWindow : Window
{
    private readonly TrainerViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new TrainerViewModel();
        DataContext = _vm;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.IsRebinding)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (_vm.HandlePreviewKeyDown(key))
                e.Handled = true;
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _vm.Dispose();
    }
}
