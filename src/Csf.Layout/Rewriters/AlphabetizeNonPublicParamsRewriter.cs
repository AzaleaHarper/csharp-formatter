using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Alphabetises parameter declarations on non-public methods and constructors
/// (spec § 4.12). Public-API parameter order is left untouched. Universal
/// exceptions are honoured: a <c>this</c> extension parameter stays first;
/// <c>CancellationToken</c> sorts last among normal parameters; optional
/// (default-valued) parameters and a <c>params</c> array stay at the tail.
/// </summary>
public sealed class AlphabetizeNonPublicParamsRewriter : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
    {
        node = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;
        return IsNonPublic(node.Modifiers)
            ? node.WithParameterList(SortParameters(node.ParameterList))
            : node;
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        node = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
        return IsNonPublic(node.Modifiers)
            ? node.WithParameterList(SortParameters(node.ParameterList))
            : node;
    }

    // Sort group, in declaration order: this-extension (0), normal (1),
    // CancellationToken (2 — last among normals), optional (3), params (4).
    private static int GroupOf(ParameterSyntax parameter)
    {
        if (parameter.Modifiers.Any(m => m.IsKind(SyntaxKind.ThisKeyword))) return 0;
        if (parameter.Modifiers.Any(m => m.IsKind(SyntaxKind.ParamsKeyword))) return 4;
        if (parameter.Default is not null) return 3;
        if (IsCancellationToken(parameter)) return 2;
        return 1;
    }

    private static bool IsCancellationToken(ParameterSyntax parameter)
    {
        string type = parameter.Type?.ToString() ?? string.Empty;
        return type == "CancellationToken"
            || type.EndsWith(".CancellationToken", StringComparison.Ordinal);
    }

    private static bool IsNonPublic(SyntaxTokenList modifiers)
    {
        bool hasNonPublicAccess = modifiers.Any(m =>
            m.IsKind(SyntaxKind.PrivateKeyword) || m.IsKind(SyntaxKind.InternalKeyword));
        bool hasPublicAccess = modifiers.Any(m =>
            m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword));
        return hasNonPublicAccess && !hasPublicAccess;
    }

    private static ParameterListSyntax SortParameters(ParameterListSyntax parameterList)
    {
        SeparatedSyntaxList<ParameterSyntax> parameters = parameterList.Parameters;
        if (parameters.Count < 2) return parameterList;

        ParameterSyntax[] sorted = parameters
            .OrderBy(GroupOf)
            .ThenBy(parameter => parameter.Identifier.ValueText, StringComparer.Ordinal)
            .ToArray();

        // Keep every separator (and its trivia) at its original slot; swap only
        // the parameter nodes. Even slots are nodes, odd slots are separators.
        SyntaxNodeOrTokenList withSeparators = parameters.GetWithSeparators();
        var rebuilt = new List<SyntaxNodeOrToken>(withSeparators.Count);
        for (int slot = 0; slot < withSeparators.Count; slot++)
        {
            rebuilt.Add(slot % 2 == 0 ? sorted[slot / 2] : withSeparators[slot]);
        }
        return parameterList.WithParameters(SyntaxFactory.SeparatedList<ParameterSyntax>(rebuilt));
    }
}
