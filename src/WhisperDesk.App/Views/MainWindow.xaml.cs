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
            await viewModel.ShutdownAsync(ActualWidth, ActualHeight);
        }
        finally
        {
            closeApproved = true;
            Close();
        }
    }
}
