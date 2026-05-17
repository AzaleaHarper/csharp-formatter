using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Central renderer for type-parameter declaration lists — the <c>&lt;T, U&gt;</c>
/// segment on generic classes, structs, records, methods, and delegates. Spec
/// § 4.3 (fits-or-chop, not chop_always); inline form via <see cref="Render"/>
/// covers every shape encountered in practice — multi-line generic param lists
/// are rare.
/// </summary>
/// <remarks>
/// Plan 2 / Task 20. Consolidates the <c>NormalizeWhitespace().ToFullString().Trim()</c>
/// pattern that <see cref="TypeVisitor"/>, <see cref="MethodVisitor"/>, and
/// <see cref="DelegateVisitor"/> were duplicating.
/// </remarks>
internal static class TypeParameterVisitor
{
    public static string Render(
        TypeParameterListSyntax? list)
        => list is null
            ? ""
            : list
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();
}
