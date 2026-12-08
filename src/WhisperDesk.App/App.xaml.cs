using System.Reflection;
using System.IO;
using System.Net.Http;
using System.Threading;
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
using WhisperDesk.Audio.Monitoring;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Audio.Waveform;
using WhisperDesk.Audio.Recovery;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Search;
using WhisperDesk.Transcription.Speakers;
using WhisperDesk.Transcription.Speech;
using WhisperDesk.Update;

namespace WhisperDesk.App;

public partial class App : Application, IDisposable
{
    private const string SingleInstanceMutexName = "WhisperDesk.SingleInstance.v1";
    private const string ActivateEventName = "WhisperDesk.Activate.v1";

    private IHost? host;
    private Mutex? singleInstanceMutex;
    private EventWaitHandle? activateEvent;
    private volatile bool shuttingDown;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Headless native-runtime probe for the packaging scripts: it must run before the
        // single-instance guard, DI, and logging, and always exits the process itself.
        if (RuntimeProbe.ShouldRun(e.Args))
        {
            RuntimeProbe.RunAndExit(e.Args);
            return;
        }

        // Single-instance guard: a second launch signals the first to surface and exits. This also closes
        // the race where two startups would recover the same interrupted folder simultaneously.
        singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isFirstInstance);
        activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        if (!isFirstInstance)
        {
            activateEvent.Set();
            singleInstanceMutex.Dispose();
            singleInstanceMutex = null;
            Shutdown();
            return;
        }

        StartActivationListener();

        var paths = new AppDataPaths();
        paths.EnsureCreated();
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Is(
                string.Equals(Environment.GetEnvironmentVariable("WHISPERDESK_LOG_LEVEL"), "Debug", StringComparison.OrdinalIgnoreCase)
                    ? Serilog.Events.LogEventLevel.Debug
                    : Serilog.Events.LogEventLevel.Information)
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
                services.AddSingleton<IInputLevelMonitor, InputLevelMonitor>();
                services.AddSingleton<IRecordingRecoveryService, RecordingRecoveryService>();
                services.AddSingleton<IPlaybackService, PlaybackService>();
                services.AddSingleton<IWaveformService, WaveformService>();
                services.AddSingleton(_ => new HttpClient
                {
                    // A finite ceiling so a black-hole connection cannot hang a request forever.
                    // Large asset downloads stream with HttpCompletionOption.ResponseHeadersRead and
                    // carry their own CancellationToken, so this only bounds connect/headers for them.
                    Timeout = TimeSpan.FromSeconds(100),
                    DefaultRequestHeaders = { { "User-Agent", "WhisperDesk" } },
                });
                services.AddSingleton<IModelManager, WhisperModelManager>();
                services.AddSingleton<ISpeakerModelManager, SpeakerModelManager>();
                services.AddSingleton<ISpeakerDiarizer, SherpaSpeakerDiarizer>();
                services.AddSingleton<ISpeechModelManager, SileroVadModelManager>();
                services.AddSingleton<ISpeechDetector, SileroSpeechDetector>();
                services.AddSingleton<IAccelerationManager, WhisperAccelerationManager>();
                services.AddSingleton<IAccelerationPackManager, CudaAccelerationPackManager>();
                services.AddSingleton(AppVersionInfo.Current);
                services.AddSingleton<IUpdateCredentialStore, DpapiUpdateCredentialStore>();
                services.AddSingleton<IUpdateService, GitHubUpdateService>();
                services.AddSingleton<INativeLogBridge, WhisperNativeLogBridge>();
                services.AddSingleton<ITranscriptRepository, TranscriptRepository>();
                services.AddSingleton<ITranscriptSearchIndex, TranscriptSearchIndex>();
                services.AddSingleton<ITranscriptExporter, TranscriptExporter>();
                services.AddSingleton<AudioTranscriptionPreprocessor>();
                services.AddSingleton<IAudioPreprocessor>(provider => provider.GetRequiredService<AudioTranscriptionPreprocessor>());
                services.AddSingleton<ISpeakerReidentifier, SpeakerReidentifier>();
                services.AddSingleton<ITranscriptionEngine, WhisperNetTranscriptionEngine>();
                services.AddSingleton<IRecordingImportService, RecordingImportService>();
                services.AddSingleton<IThemeService>(_ => new ThemeService(this));
                services.AddSingleton<IDesktopDialogService, DesktopDialogService>();
                services.AddSingleton<IClipboardService, WpfClipboardService>();
                services.AddSingleton<IWindowAlertService, WindowAlertService>();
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
        var startupSettings = await host.Services.GetRequiredService<ISettingsStore>().LoadAsync();

        // Applied before the window is created, so the first paint is already the right theme.
        var themeService = host.Services.GetRequiredService<IThemeService>();
        themeService.Apply(startupSettings.Theme);
        Log.Information("Theme {Theme} applied from setting {Setting}", themeService.Current, startupSettings.Theme);

        var backend = Enum.TryParse<ComputeBackend>(startupSettings.ComputeBackend, ignoreCase: true, out var configuredBackend)
            ? configuredBackend
            : ComputeBackend.Auto;
        var acceleration = host.Services.GetRequiredService<IAccelerationManager>();
        acceleration.Configure(backend);
        var capabilities = acceleration.Probe();
        Log.Information(
            "Whisper acceleration configured for {Backend}; VulkanAvailable={VulkanAvailable}; VulkanVersion={VulkanVersion}; CudaToolkitAvailable={CudaToolkitAvailable}; CudaPackInstalled={CudaPackInstalled}",
            backend,
            capabilities.VulkanAvailable,
            capabilities.VulkanLoaderVersion,
            capabilities.CudaToolkitAvailable,
            capabilities.CudaPackInstalled);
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

    private void StartActivationListener()
    {
        var listener = new Thread(() =>
        {
            try
            {
                while (!shuttingDown && activateEvent is not null && activateEvent.WaitOne())
                {
                    if (shuttingDown)
                    {
                        break;
                    }

                    Dispatcher.BeginInvoke(() =>
                    {
                        if (MainWindow is not { } window)
                        {
                            return;
                        }

                        if (window.WindowState == WindowState.Minimized)
                        {
                            window.WindowState = WindowState.Normal;
                        }

                        window.Activate();
                        window.Topmost = true;
                        window.Topmost = false;
                    });
                }
            }
            catch (ObjectDisposedException)
            {
                // The activation handle was disposed during shutdown; nothing more to do.
            }
            catch (AbandonedMutexException)
            {
                // A prior instance exited without releasing; safe to ignore here.
            }
        })
        {
            IsBackground = true,
            Name = "WhisperDesk single-instance listener",
        };
        listener.Start();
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

        Dispose();

        Log.CloseAndFlush();
        base.OnExit(e);
    }

    public void Dispose()
    {
        shuttingDown = true;
        try
        {
            activateEvent?.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        activateEvent?.Dispose();
        activateEvent = null;
        singleInstanceMutex?.Dispose();
        singleInstanceMutex = null;
        GC.SuppressFinalize(this);
    }
}
