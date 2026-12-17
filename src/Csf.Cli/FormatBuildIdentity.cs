using System.Reflection;
using System.Security.Cryptography;

namespace Csf.Cli;

/// <summary>
/// This csf build's formatting identity: a <see cref="Guid"/> over the module-version ids
/// of every csf assembly, which the daemon advertises on <c>op:ping</c> so a client can tell
/// a daemon running stale code after any rebuild and restart it
/// (<see cref="DaemonAutoSpawn"/>). It lives in Csf.Cli because it must see every assembly,
/// Csf.Cli's own included; a rebuild of the encoding or the protocol must restart the
/// daemon as surely as a rule change.
/// </summary>
public static class FormatBuildIdentity
{
    /// <summary>
    /// The running build's identity; deterministic builds make a module-version id
    /// content-derived, so it changes only when an assembly's content does.
    /// </summary>
    public static Guid Current { get; }
        = IdentityOf(
            FormattingAssemblies);

    /// <summary>
    /// Every csf assembly, one type from each: one list, one identity. A project left out
    /// here would let a rebuild of it keep an old daemon alive and identity-matched, so a
    /// test holds this list against the csf assemblies the CLI references.
    /// </summary>
    internal static IReadOnlyList<Assembly> FormattingAssemblies
        => [
            typeof(Csf.Daemon.DaemonServer)
                .Assembly,
            typeof(Csf.Domain.Doc)
                .Assembly,
            typeof(Csf.Io.SourceFileReader)
                .Assembly,
            typeof(Csf.Layout.CSharpDocBuilder)
                .Assembly,
            typeof(Csf.Render.DocRenderer)
                .Assembly,
            typeof(Csf.Workspace.Loading.WorkspaceModel)
                .Assembly,
            typeof(FormatRunner)
                .Assembly,
        ];

    // Sorted, so the hash does not depend on the order the assemblies are listed in.
    private static Guid IdentityOf(
        IReadOnlyList<Assembly> formattingAssemblies)
    {
        using var incrementalHash
            = IncrementalHash
                .CreateHash(
                    HashAlgorithmName.SHA1);

        foreach (var moduleVersionId in formattingAssemblies
            .Select(
                assembly => assembly
                    .ManifestModule
                    .ModuleVersionId)
            .OrderBy(
                guid => guid))
        {
            incrementalHash
                .AppendData(
                    moduleVersionId
                        .ToByteArray());
        }

        return new Guid(
            incrementalHash
                .GetHashAndReset()
                .AsSpan(
                    0,
                    16));
    }
}
