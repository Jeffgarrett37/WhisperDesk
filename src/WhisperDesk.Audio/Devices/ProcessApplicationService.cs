using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Devices;

public sealed class ProcessApplicationService(ILogger<ProcessApplicationService> logger) : IProcessApplicationService
{
    public Task<IReadOnlyList<ProcessApplicationInfo>> GetApplicationsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<ProcessApplicationInfo>>(() =>
        {
            var currentProcessId = Environment.ProcessId;
            var candidates = new List<ProcessApplicationInfo>();

            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        if (process.Id == currentProcessId || process.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(process.MainWindowTitle))
                        {
                            continue;
                        }

                        var executablePath = TryGetExecutablePath(process);
                        var description = TryGetDescription(executablePath) ?? process.ProcessName;
                        candidates.Add(new ProcessApplicationInfo(
                            process.Id,
                            process.ProcessName,
                            description,
                            process.MainWindowTitle.Trim(),
                            executablePath));
                    }
                    catch (InvalidOperationException)
                    {
                        // The process exited between enumeration and inspection.
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        // Protected processes are intentionally omitted.
                    }
                }
            }

            var results = candidates
                .GroupBy(candidate => candidate.ExecutablePath ?? $"{candidate.ProcessName}|{candidate.WindowTitle}", StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderBy(candidate => candidate.ProcessId).First())
                .OrderBy(candidate => candidate.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(candidate => candidate.WindowTitle, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();

            logger.LogInformation("Enumerated {ApplicationCount} user-facing applications for process capture", results.Length);
            return results;
        }, cancellationToken);
    }

    private static string? TryGetExecutablePath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string? TryGetDescription(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        try
        {
            var description = FileVersionInfo.GetVersionInfo(executablePath).FileDescription;
            return string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
