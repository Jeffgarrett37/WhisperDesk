using System.ComponentModel;
using System.Windows;
using WhisperDesk.App.ViewModels;

namespace WhisperDesk.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel viewModel;
    private bool closeApproved;

    public MainWindow(MainWindowViewModel viewModel)
    {
        this.viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
    }

    private async void OnSaveUpdateTokenClick(object sender, RoutedEventArgs e)
    {
        _ = sender;
        viewModel.SetUpdateToken(UpdateTokenPasswordBox.Password);
        await viewModel.SaveUpdateTokenAsync();
        UpdateTokenPasswordBox.Clear();
    }

    private async void OnClearUpdateTokenClick(object sender, RoutedEventArgs e)
    {
        _ = sender;
        UpdateTokenPasswordBox.Clear();
        await viewModel.ClearUpdateTokenAsync();
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closeApproved)
        {
            return;
        }

        e.Cancel = true;
        IsEnabled = false;
        try
        {
            var restoreBounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, ActualWidth, ActualHeight)
                : RestoreBounds;
            await viewModel.ShutdownAsync(restoreBounds, WindowState == WindowState.Maximized);
        }
        finally
        {
            closeApproved = true;
            Close();
        }
    }
}
