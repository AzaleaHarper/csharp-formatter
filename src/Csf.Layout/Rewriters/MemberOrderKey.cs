using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Names a type the same way from its declaration and from its symbol, so a decision the
/// loaded workspace makes about a type (its serialized member order is observable) reaches
/// the syntactic member reorder of any file that declares a part of it:
/// <c>Shop.Orders.Invoice+Line`1</c>, the namespace dotted, containing types joined by
/// <c>+</c>, and a generic's arity after a backtick, as in metadata.
/// </summary>
public static class MemberOrderKey
{
    /// <summary>The key of the type <paramref name="declaration"/> declares, or a part of.</summary>
    public static string Of(
        BaseTypeDeclarationSyntax declaration)
    {
        ArgumentNullException
            .ThrowIfNull(
                declaration);

        List<string> types
            = [];

        List<string> namespaces
            = [];

        for (
            SyntaxNode? node = declaration;
            node is not null;
            node = node.Parent)
        {
            switch (node)
            {
                case TypeDeclarationSyntax type:
                {
                    types
                        .Add(
                            WithArity(
                                type
                                    .Identifier
                                    .ValueText,
                                type.TypeParameterList?.Parameters.Count ?? 0));

                    break;
                }
                case BaseTypeDeclarationSyntax other:
                {
                    types
                        .Add(
                            other
                                .Identifier
                                .ValueText);

                    break;
                }
                case BaseNamespaceDeclarationSyntax ns:
                {
                    namespaces
                        .Add(
                            ns
                                .Name
                                .ToString()
                                .Replace(
                                    " ",
                                    string.Empty,
                                    StringComparison.Ordinal));

                    break;
                }
            }
        }

        types
            .Reverse();

        namespaces
            .Reverse();

        return Join(
            string
                .Join(
                    '.',
                    namespaces),
            types);
    }

    /// <summary>The key of <paramref name="type"/>; its original definition when constructed.</summary>
    public static string Of(
        INamedTypeSymbol type)
    {
        ArgumentNullException
            .ThrowIfNull(
                type);

        type
            = type
                .OriginalDefinition;

        List<string> types
            = [];

        for (
            INamedTypeSymbol? current = type;
            current is not null;
            current = current.ContainingType)
        {
            types
                .Add(
                    WithArity(
                        current.Name,
                        current.Arity));
        }

        types
            .Reverse();

        var ns
            = type
                .ContainingNamespace is
            {
                IsGlobalNamespace: false
            } containing
                ? containing
                    .ToDisplayString()
                : string.Empty;

        return Join(
            ns,
            types);
    }

    private static string WithArity(
        string name,
        int arity)
        => arity == 0
            ? name
            : $"{name}`{arity}";

    private static string Join(
        string ns,
        IReadOnlyList<string> types)
    {
        StringBuilder key
            = new();

        if (ns.Length > 0)
        {
            key
                .Append(
                    ns)
                .Append(
                    '.');
        }

        key
            .AppendJoin(
                '+',
                types);

        return key
            .ToString();
    }
}
