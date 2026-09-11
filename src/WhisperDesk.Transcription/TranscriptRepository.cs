using System.Text.Json;
using System.Text.Json.Serialization;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public sealed class TranscriptRepository : ITranscriptRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task SaveAsync(
        string recordingDirectory,
        Transcript transcript,
        CancellationToken cancellationToken = default)
    {
        // A save always upgrades a loaded version-1 transcript to the current schema; TryLoadAsync
        // leaves SchemaVersion as loaded so opening a file never rewrites it by itself.
        transcript.SchemaVersion = Transcript.CurrentSchemaVersion;
        Directory.CreateDirectory(recordingDirectory);
        var transcriptPath = Path.Combine(recordingDirectory, "transcript.json");
        var temporaryPath = transcriptPath + ".tmp";
        await using (var stream = new FileStream(
            temporaryPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            16 * 1024,
            FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(stream, transcript, JsonOptions, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporaryPath, transcriptPath, overwrite: true);
    }

    public async Task<Transcript?> TryLoadAsync(
        string recordingDirectory,
        CancellationToken cancellationToken = default)
    {
        var transcriptPath = Path.Combine(recordingDirectory, "transcript.json");
        if (!File.Exists(transcriptPath))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(transcriptPath);
            var transcript = await JsonSerializer.DeserializeAsync<Transcript>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (transcript is null || (transcript.SchemaVersion != 1 && transcript.SchemaVersion != Transcript.CurrentSchemaVersion))
            {
                return null;
            }

            TranscriptSpeakers.EnsureConsistent(transcript);
            return transcript;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task<TranscriptStatus?> TryGetStatusAsync(
        string recordingDirectory,
        CancellationToken cancellationToken = default)
    {
        var transcriptPath = Path.Combine(recordingDirectory, "transcript.json");
        if (!File.Exists(transcriptPath))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(transcriptPath);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out var schemaVersionElement))
            {
                return null;
            }

            var schemaVersion = schemaVersionElement.GetInt32();
            if (schemaVersion != 1 && schemaVersion != Transcript.CurrentSchemaVersion)
            {
                return null;
            }

            if (!root.TryGetProperty("status", out var statusElement))
            {
                return null;
            }

            var statusText = statusElement.GetString();
            return Enum.TryParse<TranscriptStatus>(statusText, ignoreCase: true, out var status) ? status : null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // schemaVersion/status present but the wrong JSON type (e.g. hand-edited or externally produced).
            return null;
        }
        catch (FormatException)
        {
            // schemaVersion a number but not a valid Int32 representation.
            return null;
        }
    }
}
