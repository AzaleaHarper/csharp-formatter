using System.Collections.Frozen;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Razor;

/// <summary>
/// The capitalised names a view knows as values. Without the project csf reads such a name as
/// a type and lays its chain out differently (csf's spec, section 4).
/// </summary>
internal static class ValueNames
{
    private static readonly FrozenSet<string> Everywhere
        = FrozenSet.Create(
            StringComparer.Ordinal,
            "BodyContent",
            "Component",
            "Context",
            "DiagnosticSource",
            "Html",
            "HtmlEncoder",
            "IsLayoutBeingRendered",
            "Json",
            "Layout",
            "Model",
            "ModelExpressionProvider",
            "Output",
            "Path",
            "PreviousSectionWriters",
            "SectionWriters",
            "TempData",
            "Url",
            "User",
            "ViewBag",
            "ViewContext",
            "ViewData");

    // What a page of Razor Pages has besides.
    private static readonly ImmutableArray<string> InAPage
        =
        [
            "HttpContext",
            "MetadataProvider",
            "ModelState",
            "PageContext",
            "Request",
            "Response",
            "RouteData",
        ];

    /// <summary>Those of every view, what this one injects, and the members it declares.</summary>
    public static IReadOnlySet<string> In(
        ViewContent page)
    {
        HashSet<string> names
            = new(
                Everywhere,
                StringComparer.Ordinal);

        foreach (var item in page.Items)
        {
            switch (item.Node)
            {
                case DirectiveNode
                    {
                        Name: "page",
                    }:
                {
                    names.UnionWith(InAPage);

                    break;
                }
                case DirectiveNode
                    {
                        Name: "inject",
                    } directive:
                {
                    names.Add(
                        directive
                            .Text[
                                (directive
                                    .Text
                                    .LastIndexOf(' ')
                                    + 1)..]
                            .Trim(';'));

                    break;
                }
                case CodeNode
                    {
                        Kind: CodeKind.Members,
                    } members:
                {
                    var root
                        = CSharpSyntaxTree.ParseText(
                            $"class View {{ {members.Code} }}")
                            .GetRoot();

                    names.UnionWith(
                        root
                            .DescendantNodes()
                            .Select(
                                static node => node switch
                                {
                                    PropertyDeclarationSyntax property => property
                                        .Identifier
                                        .ValueText,
                                    VariableDeclaratorSyntax variable => variable
                                        .Identifier
                                        .ValueText,
                                    _ => "",
                                })
                            .Where(
                                static name => name.Length > 0));

                    break;
                }
            }
        }

        return names;
    }
}
