using System.Reflection;
using System.Security.Cryptography;

namespace Csf.Cli;

/// <summary>
/// The single source of truth for "what is this csf build's formatting identity?".
/// A <see cref="Guid"/> derived from the module-version ids of every assembly that shapes
/// formatted output — including <see cref="FormatRunner"/> (Csf.Cli), which is why this
/// helper lives in Csf.Cli and not in the daemon library (Csf.Cli depends on Csf.Daemon,
/// never the reverse). The daemon handshake advertises it on <c>op:ping</c> so a client can
/// detect when an immortal daemon is running stale rules after a csf rebuild and restart it
/// (<see cref="DaemonAutoSpawn"/>).
/// </summary>
public static class FormatBuildIdentity
{
    /// <summary>
    /// The running csf build's formatting identity, computed once from the formatter
    /// assembly set. Stable for a given built set; changes when any of those assemblies
    /// is rebuilt with changed content (deterministic builds make the MVID
    /// content-derived).
    /// </summary>
    public static Guid Current { get; }
        = IdentityOf(FormattingAssemblies);

    // Every assembly whose code can change formatted output: one list, one identity.
    private static Assembly[] FormattingAssemblies
        => [
            typeof(Csf.Domain.Doc)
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
        params Assembly[] formattingAssemblies)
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
