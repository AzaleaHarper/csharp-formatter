using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Central renderer for the explicit-interface specifier — the <c>IPolicy.</c> prefix
/// an explicitly-implemented interface member carries before its name
/// (<c>void IDisposable.Dispose()</c>, <c>string IPolicy.Name</c>). Consolidates the
/// <c>WithoutTrivia().NormalizeWhitespace()</c> splice that <see cref="MethodVisitor"/>,
/// <see cref="PropertyVisitor"/>, <see cref="IndexerVisitor"/> and
/// <see cref="EventVisitor"/> all need.
/// </summary>
/// <remarks>
/// Plan 4 / Task 5. Dropping the specifier silently changes the member from an
/// interface implementation to an ordinary member, which changes semantics and can
/// create an uncompilable duplicate. The rendered text already includes the trailing
/// <c>.</c>, so callers splice it directly before the identifier slot
/// (<c>$"{returnType} {explicitInterface}{identifier}"</c>).
/// </remarks>
internal static class ExplicitInterfaceVisitor
{
    public static string Render(
        ExplicitInterfaceSpecifierSyntax? specifier)
    {
        if (specifier is null)
        {
            return "";
        }

        return specifier
            .WithoutTrivia()
            .NormalizeWhitespace()
            .ToFullString();
    }
}
