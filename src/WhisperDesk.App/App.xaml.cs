using System.Reflection;
using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Formatting.Json;
using WhisperDesk.App.Services;
using WhisperDesk.App.ViewModels;
using WhisperDesk.App.Views;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Devices;
using WhisperDesk.Audio.Import;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Audio.Recovery;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;

namespace WhisperDesk.App;

public partial class App : Application
{
    private IHost? host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var paths = new AppDataPaths();
        paths.EnsureCreated();
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.FromLogContext()
            .WriteTo.File(
                new JsonFormatter(),
                Path.Combine(paths.LogsDirectory, "whisperdesk-.jsonl"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true,
                flushToDiskInterval: TimeSpan.FromSeconds(2))
            .CreateLogger();

        host = Host.CreateDefaultBuilder()
            .UseSerilog()
            .ConfigureServices(services =>
            {
                services.AddSingleton(paths);
                services.AddSingleton<ISettingsStore, JsonSettingsStore>();
                services.AddSingleton<IRecordingStorage, RecordingStorage>();
                services.AddSingleton<RecordingStateMachine>();
                services.AddSingleton<IAudioDeviceService, WindowsAudioDeviceService>();
                services.AddSingleton<IProcessApplicationService, ProcessApplicationService>();
                services.AddSingleton<IRecordingService, RecordingService>();
                services.AddSingleton<IRecordingRecoveryService, RecordingRecoveryService>();
                services.AddSingleton<IPlaybackService, PlaybackService>();
                services.AddSingleton<IModelManager, WhisperModelManager>();
                services.AddSingleton<ITranscriptRepository, TranscriptRepository>();
                services.AddSingleton<ITranscriptExporter, TranscriptExporter>();
                services.AddSingleton<AudioTranscriptionPreprocessor>();
                services.AddSingleton<ITranscriptionEngine, WhisperNetTranscriptionEngine>();
                services.AddSingleton<IRecordingImportService, RecordingImportService>();
                services.AddSingleton<IDesktopDialogService, DesktopDialogService>();
                services.AddSingleton<IClipboardService, WpfClipboardService>();
                services.AddSingleton<TranscriptionViewModel>();
                services.AddSingleton<MainWindowViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception, "Unhandled UI exception");
            MessageBox.Show(args.Exception.Message, "WhisperDesk error", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        await host.StartAsync();
        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion ?? "unknown";
        Log.Information("WhisperDesk {Version} starting on {WindowsVersion}; x64={Is64Bit}", version, Environment.OSVersion.VersionString, Environment.Is64BitProcess);

        var viewModel = host.Services.GetRequiredService<MainWindowViewModel>();
        await viewModel.InitializeAsync();
        var window = host.Services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (host is not null)
        {
            host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            if (host is IAsyncDisposable asyncHost)
            {
                asyncHost.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            else
            {
                host.Dispose();
            }
        }

        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
