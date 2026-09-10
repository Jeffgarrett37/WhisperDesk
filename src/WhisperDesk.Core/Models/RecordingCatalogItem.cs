namespace WhisperDesk.Core.Models;

public sealed record RecordingCatalogItem(string DirectoryPath, RecordingMetadata Metadata)
{
    public string MixPath => Path.Combine(DirectoryPath, Metadata.MixFile ?? "mix.wav");

    public TimeSpan Duration => TimeSpan.FromMilliseconds(Metadata.DurationMs);

    public string DisplayName => string.IsNullOrWhiteSpace(Metadata.Name)
        ? Metadata.ImportedAudio?.OriginalFileName ?? $"Recording {Metadata.CreatedAt.LocalDateTime:g}"
        : Metadata.Name;

    public string? ImportedAudioPath => string.IsNullOrWhiteSpace(Metadata.ImportedAudio?.ManagedFile)
        ? null
        : Path.Combine(DirectoryPath, Metadata.ImportedAudio.ManagedFile);
}
