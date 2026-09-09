using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Devices;

public interface IProcessApplicationService
{
    Task<IReadOnlyList<ProcessApplicationInfo>> GetApplicationsAsync(CancellationToken cancellationToken = default);
}
