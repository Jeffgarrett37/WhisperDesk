using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using NAudio.Wave;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Tests;

public sealed class AcceptanceScriptTests
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;
    private static readonly JsonSerializerOptions MetadataJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public void VerifyRecording_HealthyMicrophoneAndComputer_Passes()
    {
        using var temporary = new TemporaryDirectory();
        CreateRecording(temporary.Path, micFrames: 12_000, computerFrames: 12_000);

        var result = RunScript("verify-recording.ps1", "-Path", temporary.Path, "-Json");

        AssertExitCode(0, result);
        using var document = JsonDocument.Parse(result.StandardOutput);
        Assert.Equal("PASS", document.RootElement.GetProperty("overall").GetString());
        Assert.All(document.RootElement.GetProperty("tracks").EnumerateArray(), track =>
            Assert.False(track.GetProperty("estimated").GetBoolean()));
    }

    [Fact]
    public void VerifyRecording_DurationSpreadBeyondTolerance_FailsDuration()
    {
        using var temporary = new TemporaryDirectory();
        CreateRecording(temporary.Path, micFrames: 12_000, computerFrames: 48_000);

        var result = RunScript("verify-recording.ps1", "-Path", temporary.Path, "-ToleranceSeconds", "0.1", "-Json");

        AssertExitCode(1, result);
        AssertCheckFailed(result.StandardOutput, "Duration");
    }

    [Fact]
    public void VerifyRecording_SilentEnabledTrack_FailsLevel()
    {
        using var temporary = new TemporaryDirectory();
        CreateRecording(temporary.Path, micFrames: 12_000, computerFrames: 12_000, silentMicrophone: true);

        var result = RunScript("verify-recording.ps1", "-Path", temporary.Path, "-Json");

        AssertExitCode(1, result);
        AssertCheckFailed(result.StandardOutput, "Level");
    }

    [Fact]
    public void VerifyRecording_ReferencedFileMissing_FailsFilesPresent()
    {
        using var temporary = new TemporaryDirectory();
        CreateRecording(temporary.Path, micFrames: 12_000, computerFrames: 12_000);
        File.Delete(Path.Combine(temporary.Path, "mic.wav"));

        var result = RunScript("verify-recording.ps1", "-Path", temporary.Path, "-Json");

        AssertExitCode(1, result);
        AssertCheckFailed(result.StandardOutput, "FilesPresent");
    }

    [Fact]
    public void VerifyRecording_StaleDataSize_FailsHeaderIntegrity()
    {
        using var temporary = new TemporaryDirectory();
        CreateRecording(temporary.Path, micFrames: 12_000, computerFrames: 12_000);
        AppendRawBytes(Path.Combine(temporary.Path, "mic.wav"), 200 * Channels * sizeof(float));

        var result = RunScript("verify-recording.ps1", "-Path", temporary.Path, "-Json");

        AssertExitCode(1, result);
        AssertCheckFailed(result.StandardOutput, "HeaderIntegrity");
    }

    [Fact]
    public void VerifyRecording_WrongWaveFormat_FailsFormat()
    {
        using var temporary = new TemporaryDirectory();
        CreateRecording(temporary.Path, micFrames: 12_000, computerFrames: 12_000);
        WriteFloatWave(Path.Combine(temporary.Path, "mic.wav"), 11_025, sampleRate: 44_100, channels: 1);

        var result = RunScript("verify-recording.ps1", "-Path", temporary.Path, "-Json");

        AssertExitCode(1, result);
        AssertCheckFailed(result.StandardOutput, "Format");
    }

    [Fact]
    public void CollectAcceptanceEvidence_SummarizesWithoutCopyingAudio()
    {
        using var temporary = new TemporaryDirectory();
        var dataRoot = Path.Combine(temporary.Path, "data");
        var recordingPath = Path.Combine(dataRoot, "Recordings", "sample-recording");
        var logsPath = Path.Combine(dataRoot, "Logs");
        var modelsPath = Path.Combine(dataRoot, "Models");
        var outputPath = Path.Combine(temporary.Path, "evidence");
        Directory.CreateDirectory(recordingPath);
        Directory.CreateDirectory(logsPath);
        Directory.CreateDirectory(modelsPath);
        CreateRecording(recordingPath, micFrames: 12_000, computerFrames: 12_000, tags: ["Secret"]);
        File.WriteAllText(Path.Combine(logsPath, "whisperdesk-test.jsonl"),
            "{\"Timestamp\":\"2026-09-10T12:00:00Z\",\"Level\":\"Error\",\"Message\":\"Synthetic failure\",\"Exception\":\"Synthetic exception\",\"Unrelated\":\"must not be copied\"}\n" +
            "{\"Timestamp\":\"2026-09-10T12:00:01Z\",\"Level\":\"Information\",\"Message\":\"Ignored\"}\n");
        File.WriteAllBytes(Path.Combine(modelsPath, "ggml-test.bin"), new byte[32]);

        var result = RunScript(
            "collect-acceptance-evidence.ps1",
            "-DataRoot", dataRoot,
            "-OutputPath", outputPath);

        AssertExitCode(0, result);
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(outputPath, "summary.json")));
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Object, root.GetProperty("environment").ValueKind);
        Assert.Single(root.GetProperty("recordings").EnumerateArray());
        Assert.Equal(1, root.GetProperty("logs").GetProperty("errorCount").GetInt32());
        Assert.Equal("Synthetic failure", root.GetProperty("logs").GetProperty("errors")[0].GetProperty("message").GetString());
        Assert.Empty(Directory.EnumerateFiles(outputPath, "*.wav", SearchOption.AllDirectories));

        // Tags are free-form user content, like transcript text: the copied recording.json must
        // never carry them into the evidence tree, even though every other field is preserved.
        var copiedMetadataPath = Path.Combine(outputPath, "recordings", "sample-recording", "recording.json");
        Assert.True(File.Exists(copiedMetadataPath));
        var copiedMetadataJson = File.ReadAllText(copiedMetadataPath);
        Assert.DoesNotContain("Secret", copiedMetadataJson, StringComparison.Ordinal);
    }

    private static void AssertCheckFailed(string json, string name)
    {
        using var document = JsonDocument.Parse(json);
        Assert.Contains(document.RootElement.GetProperty("checks").EnumerateArray(), check =>
            check.GetProperty("name").GetString() == name && check.GetProperty("status").GetString() == "FAIL");
    }

    private static void AssertExitCode(int expected, ScriptResult result) =>
        Assert.True(
            result.ExitCode == expected,
            $"Expected exit {expected}, got {result.ExitCode}.{Environment.NewLine}stdout: {result.StandardOutput}{Environment.NewLine}stderr: {result.StandardError}");

    private static ScriptResult RunScript(string scriptName, params string[] arguments)
    {
        var systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var powershell = Path.Combine(systemRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        var script = Path.Combine(RepositoryPaths.Root, "scripts", scriptName);
        var startInfo = new ProcessStartInfo
        {
            FileName = powershell,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(script);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start Windows PowerShell.");
        var standardOutput = process.StandardOutput.ReadToEnd();
        var standardError = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(30_000), $"Script timed out: {scriptName}");
        return new ScriptResult(process.ExitCode, standardOutput.Trim(), standardError.Trim());
    }

    private static void CreateRecording(
        string path,
        int micFrames,
        int computerFrames,
        bool silentMicrophone = false,
        IReadOnlyList<string>? tags = null)
    {
        Directory.CreateDirectory(path);
        WriteFloatWave(Path.Combine(path, "mic.wav"), micFrames, silent: silentMicrophone);
        WriteFloatWave(Path.Combine(path, "computer.wav"), computerFrames);
        WriteFloatWave(Path.Combine(path, "mix.wav"), Math.Max(micFrames, computerFrames));
        var metadata = new RecordingMetadata
        {
            Id = "synthetic-recording",
            CreatedAt = new DateTimeOffset(2026, 9, 10, 12, 0, 0, TimeSpan.Zero),
            DurationMs = (long)Math.Round(Math.Max(micFrames, computerFrames) * 1000d / SampleRate),
            State = RecordingState.Completed,
            Microphone = new MicrophoneMetadata
            {
                Enabled = true,
                File = "mic.wav",
                RecordedFormat = new WaveFormatMetadata(SampleRate, Channels, 32, "IeeeFloat"),
            },
            ComputerAudio = new ComputerAudioMetadata
            {
                Mode = ComputerAudioMode.System,
                File = "computer.wav",
                RecordedFormat = new WaveFormatMetadata(SampleRate, Channels, 32, "IeeeFloat"),
            },
            MixFile = "mix.wav",
            Tags = tags is null ? [] : [.. tags],
        };
        File.WriteAllText(
            Path.Combine(path, "recording.json"),
            JsonSerializer.Serialize(metadata, MetadataJsonOptions));
    }

    private static void WriteFloatWave(
        string path,
        int frames,
        int sampleRate = SampleRate,
        int channels = Channels,
        bool silent = false)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        using var writer = new WaveFileWriter(path, format);
        var buffer = new float[channels * 480];
        var written = 0;
        while (written < frames)
        {
            var take = Math.Min(480, frames - written);
            for (var frame = 0; frame < take; frame++)
            {
                var sample = silent ? 0f : 0.25f * MathF.Sin(2 * MathF.PI * 440 * (written + frame) / sampleRate);
                for (var channel = 0; channel < channels; channel++)
                {
                    buffer[(frame * channels) + channel] = sample;
                }
            }

            writer.WriteSamples(buffer, 0, take * channels);
            written += take;
        }
    }

    private static void AppendRawBytes(string path, int count)
    {
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
        stream.Write(new byte[count]);
    }

    private sealed record ScriptResult(int ExitCode, string StandardOutput, string StandardError);
}
