using System.Security.Cryptography;
using System.Text;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Update;

public sealed class DpapiUpdateCredentialStore(AppDataPaths paths) : IUpdateCredentialStore
{
    public async Task<string?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(paths.UpdateTokenFile))
        {
            return null;
        }

        try
        {
            var protectedBytes = await File.ReadAllBytesAsync(paths.UpdateTokenFile, cancellationToken);
            var bytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
            var token = Encoding.UTF8.GetString(bytes);
            CryptographicOperations.ZeroMemory(bytes);
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task SaveAsync(string token, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        Directory.CreateDirectory(paths.RootDirectory);
        var bytes = Encoding.UTF8.GetBytes(token.Trim());
        try
        {
            var protectedBytes = ProtectedData.Protect(bytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
            var temporaryPath = paths.UpdateTokenFile + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temporaryPath, protectedBytes, cancellationToken);
                File.Move(temporaryPath, paths.UpdateTokenFile, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
                CryptographicOperations.ZeroMemory(protectedBytes);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(paths.UpdateTokenFile);
        File.Delete(paths.UpdateTokenFile + ".tmp");
        return Task.CompletedTask;
    }
}
