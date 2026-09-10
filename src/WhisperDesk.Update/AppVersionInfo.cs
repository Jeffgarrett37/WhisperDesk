using System.Reflection;

namespace WhisperDesk.Update;

public sealed record AppVersionInfo(string DisplayVersion, SemanticVersion Version)
{
    public static AppVersionInfo Current { get; } = FromAssembly(
        Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly());

    public static AppVersionInfo FromAssembly(Assembly assembly)
    {
        var displayVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion ?? "0.0.0";
        return FromString(displayVersion);
    }

    public static AppVersionInfo FromString(string informationalVersion) =>
        new(informationalVersion, SemanticVersion.Parse(informationalVersion));
}
