using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Renders the explicit-interface specifier (<c>IPolicy.</c>, trailing dot included)
/// that precedes an explicitly implemented member's name, or <c>""</c> when there is
/// none.
/// </summary>
/// <remarks>
/// Dropping the specifier would turn an interface implementation into an ordinary
/// member.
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
            .NormalizeSpacing()
            .ToFullString();
    }
}
