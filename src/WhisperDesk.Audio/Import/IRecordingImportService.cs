using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Import;

public interface IRecordingImportService
{
    Task<RecordingCatalogItem> ImportAsync(string sourcePath, CancellationToken cancellationToken = default);
}
