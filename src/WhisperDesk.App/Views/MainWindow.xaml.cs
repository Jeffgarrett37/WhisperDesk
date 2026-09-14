using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

    private void OnPlaybackScrubStarted(object sender, DragStartedEventArgs e)
    {
        _ = sender;
        _ = e;
        viewModel.BeginPlaybackScrub();
    }

    private void OnPlaybackScrubCompleted(object sender, DragCompletedEventArgs e)
    {
        _ = sender;
        _ = e;
        viewModel.EndPlaybackScrub();
    }

    /// <summary>
    /// Scrolls the transcript reading view's newly-selected turn/segment into view. This is presentation
    /// logic only (no business logic): the view model owns which item is selected (search matches, seeks,
    /// speaker reassignment), and <see cref="ListBox.ScrollIntoView(object)"/> has no view-model equivalent.
    /// </summary>
    private void OnTranscriptListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _ = e;
        if (sender is ListBox { SelectedItem: { } item } list)
        {
            list.ScrollIntoView(item);
        }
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
