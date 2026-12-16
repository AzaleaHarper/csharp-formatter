using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a destructor declaration (<c>~Foo()</c>). Spec § 4.5 (Allman
/// braces), § 4.6 (block-bodied only). Destructors take no parameters and accept no
/// modifiers other than <c>extern</c>; the parameter list always renders inline.
/// </summary>
/// <remarks>
/// The body renders through <see cref="MethodBodyDoc"/>: a block through
/// <see cref="BlockVisitor"/>, an expression body as <c>=&gt; expr;</c>.
/// </remarks>
internal static class DestructorVisitor
{
    public static Doc Build(
        DestructorDeclarationSyntax destructor)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        destructor),
                AttributeVisitor
                    .Build(
                        destructor.AttributeLists),
                new DocText(
                    HeaderText(
                        destructor)),
                ParameterListVisitor
                    .Build(
                        destructor.ParameterList),
                MethodBodyDoc
                    .Build(
                        destructor),
                CommentVisitor
                    .BuildTrailing(
                        destructor),
            ]);
    }

    private static string HeaderText(
        DestructorDeclarationSyntax destructor)
    {
        // Modifiers preserved in author order. The tilde sits between modifiers and
        // the type-name identifier: `extern ~Foo`.
        var modifiers
            = destructor.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        destructor
                            .Modifiers
                            .Select(m => m.ValueText))
                    + """ """;

        var identifier
            = destructor
                .Identifier
                .IdentifierText();

        return $"{modifiers}~{identifier}";
    }
}
