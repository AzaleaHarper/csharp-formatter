using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// A reference in inactive <c>#if</c> code that csf cannot rewrite (#308): it binds to nothing
/// in the variant compilation that compiles it, or no variant compiles it at all. Its name could
/// reach the families of <paramref name="FamilyKeys"/>, so the run reports it when it reorders
/// one of them.
/// </summary>
/// <param name="Tree">The tree the reference is in.</param>
/// <param name="Position">Where the reference starts, or where its branch does.</param>
/// <param name="Kind">What the reference does, which says what <paramref name="Name"/> is.</param>
/// <param name="Name">The name it calls, the type it hands over, or the member it may reach.</param>
/// <param name="FamilyKeys">The families it could reach.</param>
internal sealed record UnboundReference(
    SyntaxTree Tree,
    int Position,
    UnboundReferenceKind Kind,
    string Name,
    IReadOnlyList<string> FamilyKeys);

internal enum UnboundReferenceKind
{
    /// <summary>A call, or a construction that names its type, that binds to nothing.</summary>
    Call,
    /// <summary>A target-typed <c>new(…)</c> that binds to nothing.</summary>
    TargetTypedNew,
    /// <summary>A type handed to <c>typeof</c> or to a type argument of a call that binds to nothing.</summary>
    ReflectedType,
    /// <summary>Code that no symbol set compiles, so nothing in it binds.</summary>
    CompiledNowhere,
}
