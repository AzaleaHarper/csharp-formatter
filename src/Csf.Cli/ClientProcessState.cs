using System.Collections;

namespace Csf.Cli;

/// <summary>
/// A client's environment variables and working directory, put in place of the daemon's for
/// one run and given back after it. The run then reads what it would read in the client's own
/// process: MSBuild takes environment variables as properties, the SDK is found from them,
/// and <c>dotnet</c> finds <c>global.json</c> from the working directory. The daemon serves
/// one run at a time, so no other run sees them.
/// </summary>
internal sealed class ClientProcessState
    : IDisposable
{
    private readonly Dictionary<string, string> _daemonEnvironment;

    private readonly string _daemonWorkingDirectory;

    private ClientProcessState(
        Dictionary<string, string> daemonEnvironment,
        string daemonWorkingDirectory)
    {
        _daemonEnvironment
            = daemonEnvironment;

        _daemonWorkingDirectory
            = daemonWorkingDirectory;
    }

    /// <summary>
    /// Puts <paramref name="environment"/> and <paramref name="workingDirectory"/> in place,
    /// or throws, leaving the daemon's own, when the folder cannot be the working directory.
    /// </summary>
    public static ClientProcessState Apply(
        IReadOnlyDictionary<string, string> environment,
        string workingDirectory)
    {
        ClientProcessState clientProcessState
            = new(
                Current(),
                Directory.GetCurrentDirectory());

        Directory
            .SetCurrentDirectory(
                workingDirectory);

        Replace(
            environment);

        return clientProcessState;
    }

    /// <summary>
    /// Every environment variable of this process.
    /// </summary>
    public static Dictionary<string, string> Current()
        => Environment
            .GetEnvironmentVariables()
            .Cast<DictionaryEntry>()
            .ToDictionary(
                entry => (string)entry.Key,
                entry =>
                    (string?)entry
                        .Value
                    ?? "");

    public void Dispose()
    {
        Replace(
            _daemonEnvironment);

        Directory
            .SetCurrentDirectory(
                _daemonWorkingDirectory);
    }

    private static void Replace(
        IReadOnlyDictionary<string, string> environment)
    {
        foreach (var name in Current()
                .Keys
                .Where(
                    name =>
                        !environment
                            .ContainsKey(
                                name)))
        {
            Environment
                .SetEnvironmentVariable(
                    name,
                    null);
        }

        foreach (var (name, value) in environment)
        {
            Environment
                .SetEnvironmentVariable(
                    name,
                    value);
        }
    }
}
