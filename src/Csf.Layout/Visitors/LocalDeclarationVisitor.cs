using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a local declaration statement: the <c>=</c> starts a continuation line
/// (spec § 3), except that a <c>using var</c> keeps a value written whole beside it (spec § 3,
/// exception 5), and the name goes below a long type (spec § 6).
/// </summary>
/// <remarks>
/// <see cref="Rewriters.SplitVariableDeclarationRewriter"/> has already split a statement of
/// several declarators (spec § 6), so one reaches here only when it could not be split.
/// </remarks>
internal static class LocalDeclarationVisitor
{
    public static Doc Build(
        LocalDeclarationStatementSyntax local)
    {
        if (TryBuildSingleInitializerDoc(local) is { } singleInitializerDoc)
        {
            return singleInitializerDoc;
        }

        var declarationText
            = NormalizedText.SafeFlatText(local);

        // Without an initializer the name goes below a long type only when the pieces of the
        // single declarator give back the text exactly, which several declarators never do.
        if (local
                .Declaration
                .Variables[0] is
            {
                Initializer: null,
                ArgumentList: null,
            } variable
            && declarationText.EndsWith(';')
            && HeadDoc(
                afterName: DocEmpty.Instance,
                declarator: variable,
                headerText: declarationText[..^1],
                local: local) is DocBreakBeforeTail headDoc)
        {
            return new DocConcat(
                [
                    headDoc,
                    new DocText(";"),
                ]);
        }

        return new DocText(declarationText);
    }

    private static Doc? TryBuildSingleInitializerDoc(
        LocalDeclarationStatementSyntax local)
    {
        if (local
            .Declaration
            .Variables
            .Count
            != 1)
        {
            return null;
        }

        var variableDeclaratorSyntax
            = local
                .Declaration
                .Variables[0];

        if (variableDeclaratorSyntax.Initializer is null
            || variableDeclaratorSyntax.ArgumentList is not null)
        {
            return null;
        }

        // The `=` clause goes with the name, so a name below a long type takes it one level
        // deeper (spec § 6). A `using var` declares a resource as a `using (...)` header does
        // and takes its shape (spec § 3, exception 5).
        var initializer
            = variableDeclaratorSyntax.Initializer;

        var clause
            = EqualsClauseDoc.BuildClause(
                initializer,
                "=",
                DocEmpty.Instance);

        Doc WithAfterName(
            Doc afterName)
            => new DocConcat(
                [
                    HeadDoc(
                        afterName: afterName,
                        declarator: variableDeclaratorSyntax,
                        headerText: HeaderText(
                            variableDeclaratorSyntax,
                            local),
                        local: local),
                    new DocText(";"),
                ]);

        if (!local
            .UsingKeyword
            .IsKind(SyntaxKind.UsingKeyword)
            || HeaderDeclarationDoc.JoinedValueAfterName(
                initializer,
                DocEmpty.Instance) is not { } joined)
        {
            return WithAfterName(clause);
        }

        // A value written whole stays beside `=` while the line fits in 80 columns. Past it,
        // the name stays beside its type while that fits, and the value splits at `=` as any
        // other value does; a type and name too long together put the name below (§ 6), and
        // there the value stays beside it while that line fits.
        return AtomJoin.BesideOperatorWhileItFits(
            WithAfterName(joined),
            asAnyOther: new DocFirstFit(
                Preferred: WithAfterName(clause),
                Fallback: WithAfterName(
                    AtomJoin.WhileItFits(
                        joined,
                        asAnyOther: clause)),
                Head: HeadDoc(
                    afterName: DocEmpty.Instance,
                    declarator: variableDeclaratorSyntax,
                    headerText: HeaderText(
                        variableDeclaratorSyntax,
                        local),
                    local: local)),
            operatorToken: initializer.EqualsToken,
            value: initializer.Value);
    }

    /// <summary>
    /// The head <see cref="DeclarationHeadDoc"/> builds when its pieces give back
    /// <paramref name="headerText"/> exactly; otherwise the text as it is (a comment between
    /// the pieces, say).
    /// </summary>
    private static Doc HeadDoc(
        Doc afterName,
        VariableDeclaratorSyntax declarator,
        string headerText,
        LocalDeclarationStatementSyntax local)
        => DeclarationHeadDoc.BuildWhenItIsTheText(
            afterName: afterName,
            headerText: headerText,
            name: declarator
                .Identifier
                .IdentifierText(),
            prefix: string.Concat(
                new[]
                {
                    local.AwaitKeyword,
                    local.UsingKeyword,
                }
                    .Where(
                        keyword => !keyword.IsKind(SyntaxKind.None))
                    .Select(keyword => $"{keyword.ValueText} "))
                + DeclarationHeadDoc.ModifiersText(local.Modifiers),
            type: local
                .Declaration
                .Type);

    private static string HeaderText(
        VariableDeclaratorSyntax declarator,
        LocalDeclarationStatementSyntax local)
    {
        // Normalizing the local with an initializer-less declarator covers every optional
        // component (await, using, modifiers, generic types) without a builder per component;
        // the `;` it appends is dropped.
        var variableDeclaratorSyntax
            = SyntaxFactory.VariableDeclarator(declarator.Identifier);

        var variableDeclarationSyntax
            = local
                .Declaration
                .WithVariables(
                    SyntaxFactory.SingletonSeparatedList(
                        variableDeclaratorSyntax));

        var localDeclarationStatementSyntax
            = local
                .WithDeclaration(variableDeclarationSyntax)
                .WithSemicolonToken(
                    SyntaxFactory.Token(SyntaxKind.SemicolonToken))
                .WithoutTrivia();

        var withoutInitializer
            = NormalizedText.FlatText(localDeclarationStatementSyntax);

        return withoutInitializer.EndsWith(';')
            ? withoutInitializer[..^1]
            : withoutInitializer;
    }
}
