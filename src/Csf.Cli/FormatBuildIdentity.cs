using System.Reflection;
using System.Security.Cryptography;

namespace Csf.Cli;

/// <summary>
/// The single source of truth for "what is this csf build's formatting identity?".
/// A <see cref="Guid"/> derived from the module-version ids of every csf assembly: the
/// formatting rules (Csf.Domain, Csf.Layout, Csf.Render, Csf.Workspace), the file reading
/// and writing the formatted text goes through (Csf.Io), the daemon protocol and transport
/// the client and server speak (Csf.Daemon), and <see cref="FormatRunner"/> (Csf.Cli) —
/// which is why this helper lives in Csf.Cli and not in the daemon library (Csf.Cli depends
/// on Csf.Daemon, never the reverse). The daemon handshake advertises it on <c>op:ping</c>
/// so a client can detect when an immortal daemon is running stale code after ANY csf
/// rebuild and restart it (<see cref="DaemonAutoSpawn"/>); a rebuild that changed only the
/// encoding handling or the protocol must restart the daemon as surely as a rule change.
/// </summary>
public static class FormatBuildIdentity
{
    /// <summary>
    /// The running csf build's identity, computed once from every csf assembly. Stable for
    /// a given built set; changes when any of those assemblies is rebuilt with changed
    /// content (deterministic builds make the MVID content-derived).
    /// </summary>
    public static Guid Current { get; }
        = IdentityOf(FormattingAssemblies);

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

    // The leading 16 bytes of the SHA-1 over the assemblies' module-version ids in sorted
    // order: order-independent, and different when any assembly is rebuilt with changed content.
    private static Guid IdentityOf(
        IReadOnlyList<Assembly> formattingAssemblies)
    {
        using var incrementalHash
            = IncrementalHash
                .CreateHash(
                    HashAlgorithmName.SHA1);

        foreach (var moduleVersionId in formattingAssemblies
                .Select(
                    assembly =>
                        assembly
                            .ManifestModule
                            .ModuleVersionId)
                .OrderBy(guid => guid))
        {
            incrementalHash
                .AppendData(
                    moduleVersionId.ToByteArray());
        }

        return new Guid(
            incrementalHash
                .GetHashAndReset()
                .AsSpan(
                    0,
                    16));
    }
}
