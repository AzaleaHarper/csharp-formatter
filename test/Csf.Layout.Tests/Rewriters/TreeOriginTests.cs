using System.Text;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Unit tests for <see cref="TreeOrigin"/> — the helper that puts a rewritten root back into a
/// tree carrying the parse options (language version, preprocessor symbols), the path and the
/// encoding of the tree it was rewritten from. Roslyn gives a rewritten root a tree of its own,
/// parsed as if with the default options and no path, so a project bound at C# 13 would be
/// re-bound at the newest C# after every rule and the workspace could not find its file.
/// </summary>
public sealed class TreeOriginTests
{
    private const string OriginPath
        = "/proj/Origin.cs";

    private const string Source
        = "class C { void M() { } }";

    [Fact]
    public void A_Rewritten_Root_Has_Lost_Its_Origin_Before_Restore()
    {
        // The premise the helper exists for: the tree Roslyn gives the root a CSharpSyntaxRewriter
        // returns is a new one with no path and the default options, not the origin. Were this
        // ever to change, Restore would be dead code and this test says so.
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13));

        var rewritten
            = RenameMethod(
                origin);

        Assert
            .NotSame(
                origin,
                rewritten
                    .SyntaxTree);

        Assert
            .Equal(
                string.Empty,
                rewritten
                    .SyntaxTree
                    .FilePath);

        Assert
            .NotEqual(
                LanguageVersion.CSharp13,
                LanguageVersionOf(
                    rewritten
                        .SyntaxTree));
    }

    [Fact]
    public void Restore_Copies_A_Root_Whose_Tree_Has_The_Origin_Path_But_Other_Options()
    {
        // Same path, other language version: the options are what the rebind needs, so the root
        // is moved into a tree with the origin's.
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13));

        var root
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp12))
                .GetRoot();

        var restored
            = TreeOrigin
                .Restore(
                    origin,
                    root);

        Assert
            .NotSame(
                root,
                restored);

        Assert
            .Equal(
                LanguageVersion.CSharp13,
                LanguageVersionOf(
                    restored
                        .SyntaxTree));
    }

    [Fact]
    public void Restore_Keeps_The_Encoding()
    {
        var origin
            = CSharpSyntaxTree
                .ParseText(
                    SourceText
                        .From(
                            Source,
                            Encoding.Latin1),
                    options: OptionsAt(
                        LanguageVersion.CSharp13),
                    path: OriginPath);

        var restored
            = TreeOrigin
                .Restore(
                    origin,
                    RenameMethod(
                        origin));

        Assert
            .Equal(
                Encoding.Latin1,
                restored
                    .SyntaxTree
                    .Encoding);
    }

    [Fact]
    public void Restore_Keeps_The_File_Path()
    {
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13));

        var restored
            = TreeOrigin
                .Restore(
                    origin,
                    RenameMethod(
                        origin));

        Assert
            .Equal(
                OriginPath,
                restored
                    .SyntaxTree
                    .FilePath);
    }

    [Fact]
    public void Restore_Keeps_The_Language_Version()
    {
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13));

        var restored
            = TreeOrigin
                .Restore(
                    origin,
                    RenameMethod(
                        origin));

        Assert
            .Equal(
                LanguageVersion.CSharp13,
                LanguageVersionOf(
                    restored
                        .SyntaxTree));
    }

    private static LanguageVersion LanguageVersionOf(
        SyntaxTree syntaxTree)
        => ((CSharpParseOptions)syntaxTree
            .Options)
            .LanguageVersion;

    [Fact]
    public void Restore_Keeps_The_Preprocessor_Symbols()
    {
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13)
                    .WithPreprocessorSymbols(
                        "FOO",
                        "BAR"));

        var restored
            = TreeOrigin
                .Restore(
                    origin,
                    RenameMethod(
                        origin));

        Assert
            .Equal(
                [
                    "FOO",
                    "BAR"
                ],
                restored
                    .SyntaxTree
                    .Options
                    .PreprocessorSymbolNames);
    }

    [Fact]
    public void Restore_Keeps_The_Rewrite()
    {
        // The restored root is a copy in a new tree, so the edit must survive the copy and the
        // caller must be able to go on with the returned root: its tree's root IS the returned root.
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13));

        var rewritten
            = RenameMethod(
                origin);

        var restored
            = TreeOrigin
                .Restore(
                    origin,
                    rewritten);

        Assert
            .Contains(
                "Renamed",
                restored
                    .ToFullString());

        Assert
            .True(
                restored
                    .IsEquivalentTo(
                        rewritten));

        Assert
            .Same(
                restored,
                restored
                    .SyntaxTree
                    .GetRoot());
    }

    [Fact]
    public void Restore_Leaves_The_Origin_Tree_Unchanged()
    {
        // The origin is immutable: Restore builds a sibling tree from it and never edits it, so
        // a caller that still holds the origin (the file's pre-rewrite text) keeps the old root.
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13));

        var restored
            = TreeOrigin
                .Restore(
                    origin,
                    RenameMethod(
                        origin));

        Assert
            .NotSame(
                origin,
                restored
                    .SyntaxTree);

        Assert
            .DoesNotContain(
                "Renamed",
                origin
                    .GetRoot()
                    .ToFullString());
    }

    // A rewrite the way the rules make them: a CSharpSyntaxRewriter renames the method M, so the
    // root's tree is the one Roslyn gives a rewritten root rather than the origin.
    private static CompilationUnitSyntax RenameMethod(
        SyntaxTree origin)
        => (CompilationUnitSyntax)new MethodRenamer()
            .Visit(
                origin
                    .GetRoot());

    [Fact]
    public void Restore_Returns_The_Same_Root_When_It_Is_Already_In_The_Origin()
    {
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13));

        var root
            = origin
                .GetRoot();

        Assert
            .Same(
                root,
                TreeOrigin
                    .Restore(
                        origin,
                        root));
    }

    [Fact]
    public void Restore_Returns_The_Same_Root_When_Its_Tree_Already_Has_The_Origin_Path_And_Options()
    {
        // A root edited with ReplaceToken (unlike one a rewriter returns) is given a tree with the
        // edited tree's path and options, so it already carries everything Restore would give it
        // and no copy is made.
        var origin
            = ParseOrigin(
                OptionsAt(
                    LanguageVersion.CSharp13));

        var root
            = origin
                .GetCompilationUnitRoot();

        var identifier
            = root
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single()
                .Identifier;

        var edited
            = root
                .ReplaceToken(
                    identifier,
                    RenamedIdentifier(
                        identifier));

        Assert
            .NotSame(
                origin,
                edited
                    .SyntaxTree);

        Assert
            .Same(
                edited,
                TreeOrigin
                    .Restore(
                        origin,
                        edited));
    }

    private static SyntaxTree ParseOrigin(
        CSharpParseOptions options)
        => CSharpSyntaxTree
            .ParseText(
                Source,
                options: options,
                path: OriginPath);

    private static CSharpParseOptions OptionsAt(
        LanguageVersion languageVersion)
        => new CSharpParseOptions()
            .WithLanguageVersion(
                languageVersion);

    private static SyntaxToken RenamedIdentifier(
        SyntaxToken identifier)
        => SyntaxFactory
            .Identifier(
                "Renamed")
            .WithTriviaFrom(
                identifier);

    private sealed class MethodRenamer
        : CSharpSyntaxRewriter
    {
        public override SyntaxNode VisitMethodDeclaration(
            MethodDeclarationSyntax node)
            => node
                .WithIdentifier(
                    RenamedIdentifier(
                        node
                            .Identifier));
    }
}
