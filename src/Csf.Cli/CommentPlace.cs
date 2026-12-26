using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Cli;

/// <summary>
/// Where a comment (or a directive) csf could not keep stands in the file as it was read.
/// </summary>
/// <remarks>
/// The checks that refuse a file look at the tree after the rewriters: its lines are not the
/// file's, and its members may have moved. The same comment is found in the file by its text,
/// by the member it belongs to, and by its turn among that member's comments with that text.
/// Where that does not single one comment out (two overloads that hold the same comment),
/// every line it may be on is given, so that a line is never named that may be the wrong one.
/// </remarks>
internal static class CommentPlace
{
    private const int MaxShownLength
        = 60;

    /// <summary>
    /// The place in <paramref name="fileText"/> of <paramref name="trivia"/>, a comment or
    /// directive of a tree made from that text; null when the file holds no such text.
    /// </summary>
    public static Found? Find(
        string fileText,
        SyntaxTrivia trivia)
    {
        var key
            = Key(trivia);

        var owner
            = Owner(trivia);

        var ownerPath
            = PathOf(owner);

        var inFile
            = Significant(
                CSharpSyntaxTree.ParseText(fileText)
                    .GetRoot())
                .Where(
                    candidate => Key(candidate)
                        == key)
                .ToList();

        if (inFile.Count == 0)
        {
            return null;
        }

        if (inFile.Count == 1)
        {
            return FoundAt(
                inFile[0],
                []);
        }

        var ofTheOwner
            = inFile
                .Where(
                    candidate => PathOf(
                        Owner(candidate))
                        == ownerPath)
                .ToList();

        if (ofTheOwner.Count == 0)
        {
            return FoundAt(
                inFile[0],
                inFile);
        }

        // The turn of the comment among those of its own member with the same text: members
        // move as a whole, so the turn inside one is the same in the file.
        var turn
            = Significant(owner)
                .Where(
                    candidate => Key(candidate)
                        == key
                        && Owner(candidate)
                            == owner)
                .TakeWhile(
                    candidate => candidate != trivia)
                .Count();

        var isOneMember
            = ofTheOwner
                .Select(Owner)
                .Distinct()
                .Count()
            == 1;

        return isOneMember
            && turn < ofTheOwner.Count
            ? FoundAt(
                ofTheOwner[turn],
                [])
            : FoundAt(
                ofTheOwner[0],
                ofTheOwner);
    }

    // The text without its whitespace and in lower case: a rewriter may re-indent a comment
    // and change the case of a TODO marker, and it is still that comment.
    private static string Key(
        SyntaxTrivia trivia)
    {
        var text
            = trivia.ToFullString();

        StringBuilder key
            = new(text.Length);

        foreach (var character in text)
        {
            if (!char.IsWhiteSpace(character))
            {
                key.Append(
                    char.ToLowerInvariant(character));
            }
        }

        return key.ToString();
    }

    // The innermost member the trivia stands in, or the whole file for one outside every
    // member. A top-level statement is no member here: such statements keep their order.
    private static SyntaxNode Owner(
        SyntaxTrivia trivia)
    {
        var node
            = trivia
                .Token
                .Parent;

        if (node is null)
        {
            throw new InvalidOperationException("a trivia without a tree");
        }

        return node
            .AncestorsAndSelf()
            .FirstOrDefault(
                ancestor => ancestor is MemberDeclarationSyntax
                    and not GlobalStatementSyntax)
            ?? node
                .SyntaxTree
                .GetRoot();
    }

    // The member's name with the names of what it stands in, outermost first: what stays the
    // same when members are put in another order or a namespace changes its form.
    private static string PathOf(
        SyntaxNode owner)
        => string.Join(
            "/",
            owner
                .AncestorsAndSelf()
                .OfType<MemberDeclarationSyntax>()
                .Reverse()
                .Select(NameOf));

    private static string NameOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            BaseNamespaceDeclarationSyntax @namespace => $"namespace {@namespace.Name}",
            TypeDeclarationSyntax type => $"type {type.Identifier.Text}`{type.TypeParameterList?.Parameters.Count ?? 0}",
            BaseTypeDeclarationSyntax type => $"type {type.Identifier.Text}",
            DelegateDeclarationSyntax @delegate => $"delegate {@delegate.Identifier.Text}",
            MethodDeclarationSyntax method => $"method {method.ExplicitInterfaceSpecifier}{method.Identifier.Text}`{method.TypeParameterList?.Parameters.Count ?? 0}{TypesOf(method.ParameterList)}",
            ConstructorDeclarationSyntax constructor => $"constructor {constructor.Modifiers.Any(SyntaxKind.StaticKeyword)}{TypesOf(constructor.ParameterList)}",
            DestructorDeclarationSyntax => "finalizer",
            OperatorDeclarationSyntax @operator => $"operator {@operator.OperatorToken.Text}{TypesOf(@operator.ParameterList)}",
            ConversionOperatorDeclarationSyntax conversion => $"conversion {Squeezed(conversion.Type.ToString())}{TypesOf(conversion.ParameterList)}",
            PropertyDeclarationSyntax property => $"property {property.ExplicitInterfaceSpecifier}{property.Identifier.Text}",
            IndexerDeclarationSyntax indexer => $"indexer {indexer.ExplicitInterfaceSpecifier}{TypesOf(indexer.ParameterList)}",
            EventDeclarationSyntax @event => $"event {@event.ExplicitInterfaceSpecifier}{@event.Identifier.Text}",
            BaseFieldDeclarationSyntax field => $"field {field.Declaration.Variables.FirstOrDefault()?.Identifier.Text}",
            EnumMemberDeclarationSyntax enumMember => $"value {enumMember.Identifier.Text}",
            _ => "member",
        };

    // The parameter types in a fixed order: csf may reorder a member's parameters.
    private static string TypesOf(
        BaseParameterListSyntax parameterList)
        => $"({string.Join(
            ",",
            parameterList
                .Parameters
                .Select(
                    parameter => Squeezed(
                        parameter.Type?.ToString()
                            ?? ""))
                .Order(StringComparer.Ordinal))})";

    private static string Squeezed(
        string text)
        => string.Concat(
            text.Where(
                character => !char.IsWhiteSpace(character)));

    // What csf must keep: everything but the whitespace and line breaks it lays out.
    private static IEnumerable<SyntaxTrivia> Significant(
        SyntaxNode node)
        => node
            .DescendantTrivia(descendIntoTrivia: true)
            .Where(
                trivia => trivia.Kind() is not (SyntaxKind.WhitespaceTrivia
                    or SyntaxKind.EndOfLineTrivia));

    private static Found FoundAt(
        SyntaxTrivia trivia,
        IReadOnlyList<SyntaxTrivia> oneOf)
        => new(
            LineOf(trivia),
            oneOf
                .Select(LineOf)
                .ToList(),
            Shown(trivia));

    private static int LineOf(
        SyntaxTrivia trivia)
        => trivia
            .GetLocation()
            .GetLineSpan()
            .StartLinePosition
            .Line
        + 1;

    /// <summary>What a message calls <paramref name="trivia"/>.</summary>
    public static string NounFor(
        SyntaxTrivia trivia)
    {
        if (trivia.IsDirective)
        {
            return "directive";
        }

        return trivia.Kind() switch
        {
            SyntaxKind.SingleLineCommentTrivia
                or SyntaxKind.MultiLineCommentTrivia
                or SyntaxKind.SingleLineDocumentationCommentTrivia
                or SyntaxKind.MultiLineDocumentationCommentTrivia
                or SyntaxKind.DocumentationCommentExteriorTrivia => "comment",
            SyntaxKind.DisabledTextTrivia => "inactive code",
            _ => "text",
        };
    }

    /// <summary>
    /// The first line of <paramref name="trivia"/>'s text, cut where it is long: what a
    /// message quotes.
    /// </summary>
    public static string Shown(
        SyntaxTrivia trivia)
    {
        var firstLine
            = trivia
                .ToFullString()
                .Trim()
                .Split('\n')[0]
                .TrimEnd();

        return firstLine.Length > MaxShownLength
            ? $"{firstLine[..MaxShownLength]}…"
            : firstLine;
    }

    /// <summary>
    /// A comment's place: its <paramref name="Line"/> in the file, counted from one, and its
    /// <paramref name="Text"/> as the file has it. <paramref name="OneOfLines"/> is empty when
    /// the line is certain; otherwise the comment is one of several with the same text, on
    /// these lines, and <paramref name="Line"/> is the first of them.
    /// </summary>
    public sealed record Found(
        int Line,
        IReadOnlyList<int> OneOfLines,
        string Text);
}
