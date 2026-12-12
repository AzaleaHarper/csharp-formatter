using System.Reflection;
using Csf.Io;

namespace Csf.Cli;

/// <summary>
/// The single source of truth for "what is this csf build's formatting identity?".
/// A <see cref="Guid"/> derived (via <see cref="FormatCache.BuildIdentityOf"/>) from
/// the module-version ids of every assembly that shapes formatted output — including
/// <see cref="FormatRunner"/> (Csf.Cli), which is why this helper lives in Csf.Cli and
/// not in the daemon library (Csf.Cli depends on Csf.Daemon, never the reverse).
/// <para>
/// Two consumers share it so they cannot drift: the in-process format path seeds the
/// on-disk <see cref="FormatCache"/> with it (<c>FormatCache.UseBuildIdentity</c>), and
/// the daemon handshake advertises it on <c>op:ping</c> so a client can detect when an
/// immortal daemon is running stale rules after a csf rebuild and restart it
/// (<see cref="DaemonAutoSpawn"/>).
/// </para>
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
        = FormatCache
            .BuildIdentityOf(
                FormattingAssemblies);

    // Every assembly whose code can change formatted output. Kept private so the two
    // call sites (cache seeding + daemon handshake) can never compute the identity over
    // a divergent set — DRY: one list, one identity.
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
}
