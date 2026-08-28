using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Unit tests for <see cref="CompilationUsageIndex"/> — the whole-compilation REACHABILITY
/// (mark-and-sweep over private methods) that powers <c>unused_private_member</c>'s method
/// removal. The index does NOT answer the flat "is this symbol referenced anywhere" question
/// (a dead method that calls a dead method would make the callee look used); it answers "is
/// this private method reachable from a LIVE anchor", so a whole dead cluster is dead in one
/// pass.
/// </summary>
/// <remarks>
/// A reference site whose enclosing member is itself a removal-candidate private method
/// records an EDGE (encloser → referenced); a reference from any other context (a public
/// member body, a field initializer, a top-level statement, an attribute) ANCHORS the
/// referenced method as live. <c>IsLive</c> is the transitive closure of the anchors over
/// the edges. Conservative throughout: an unresolved/ambiguous reference counts as a use.
/// </remarks>
public sealed class CompilationUsageIndexTests
{
    [Fact]
    public void A_Method_Called_From_A_Public_Method_Is_Live()
    {
        var (
            index,
            type)
            = IndexForType(
                "class C { private void M(){} public void Use(){ M(); } }",
                "C");

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "M",
                            type)));
    }

    private static (CompilationUsageIndex Index, INamedTypeSymbol Type) IndexForType(
        string source,
        string typeName)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source,
                    options: DocCommentParseOptions());

        var cSharpCompilation
            = CompilationOf(
                syntaxTree);

        return (
            CompilationUsageIndex
                .ForCompilation(
                    cSharpCompilation),
            TypeNamedIn(
                cSharpCompilation,
                syntaxTree,
                typeName));
    }

    // A cref like <see cref="M"/> is only bound when doc comments are parsed; the default parse
    // options strip them. This turns doc-comment parsing on so the cref test is real.
    private static CSharpParseOptions DocCommentParseOptions()
        => new CSharpParseOptions()
            .WithDocumentationMode(
                DocumentationMode.Parse);

    private static CSharpCompilation CompilationOf(
        params SyntaxTree[] syntaxTrees)
        => CSharpCompilation
            .Create(
                assemblyName: "UsageIndexProbe",
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary),
                references: [
                    MetadataReference
                        .CreateFromFile(
                            typeof(object)
                                .Assembly
                                .Location)
                ],
                syntaxTrees: syntaxTrees);

    private static INamedTypeSymbol TypeNamedIn(
        CSharpCompilation compilation,
        SyntaxTree syntaxTree,
        string typeName)
        => syntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Select(
                declaration =>
                    compilation
                        .GetSemanticModel(
                            syntaxTree)
                        .GetDeclaredSymbol(
                            declaration))
            .OfType<INamedTypeSymbol>()
            .First(symbol => symbol.Name == typeName);

    private static IMethodSymbol MethodNamed(
        string name,
        INamedTypeSymbol type)
        => type
            .GetMembers(
                name)
            .OfType<IMethodSymbol>()
            .Single();

    [Fact]
    public void A_Method_Called_Only_From_A_Live_Partial_Method_Implementation_Body_Is_Live()
    {
        // Helper is called only from inside the body of a partial-method IMPLEMENTATION, and the
        // partial M() is itself called by a public method P(). The call `M()` binds to the
        // DEFINITION part; GetDeclaredSymbol on the impl body's encloser yields the IMPLEMENTATION
        // part — different symbols whose OriginalDefinitions are NOT unified. Canonicalizing both
        // through the partial-definition part makes the encloser of Helper's call site resolve to
        // the SAME node that P()'s call anchors, so the live closure reaches Helper. (Without it the
        // Helper edge is keyed under a never-anchored impl symbol and Helper is reported dead.)
        var (
            index,
            type)
            = IndexForType(
                """partial class C { partial void M(); public void P(){ M(); } partial void M(){ Helper(); } private void Helper(){} }""",
                "C");

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "Helper",
                            type)));
    }

    [Fact]
    public void A_Method_Called_Only_From_An_Attribute_Protected_Private_Method_Is_Live()
    {
        // Helper is called only from Caller, a private method carrying a (custom, reflection-style)
        // attribute. Caller is NOT a removal-candidate ENCLOSER — the attribute guard means it is
        // never removed, so a framework that invokes it by reflection genuinely runs its call to
        // Helper. The call must therefore ANCHOR Helper live, not be a dead-to-dead edge. (Were
        // Caller treated as a candidate encloser, Helper would be wrongly removed.)
        var (
            index,
            type)
            = IndexForType(
                """class FactAttribute : System.Attribute { } class C { [Fact] private void Caller(){ Helper(); } private void Helper(){} }""",
                "C");

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "Helper",
                            type)));
    }

    [Fact]
    public void A_Method_In_A_Live_Cluster_Reached_Transitively_Is_Live()
    {
        // Use() -> A() -> B(): the anchor Use() reaches A directly and B transitively. Both live.
        var (
            index,
            type)
            = IndexForType(
                """class C { private void A(){ B(); } private void B(){} public void Use(){ A(); } }""",
                "C");

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "A",
                            type)));

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "B",
                            type)));
    }

    [Fact]
    public void A_Method_Referenced_As_A_Method_Group_Is_Live()
    {
        var (
            index,
            type)
            = IndexForType(
                "class C { private void M(){} public void Use(){ System.Action a = M; } }",
                "C");

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "M",
                            type)));
    }

    [Fact]
    public void A_Method_Referenced_By_A_Cref_Doc_Comment_Is_Live()
    {
        // <see cref="M"/> binds to M (the compiler resolves crefs to symbols). A method
        // documented but otherwise uncalled is referenced — kept.
        var (
            index,
            type)
            = IndexForType(
                "class C {\n    /// <see cref=\"M\"/>\n    public void Doc(){}\n    private void M(){}\n}",
                "C");

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "M",
                            type)));
    }

    [Fact]
    public void A_Method_Referenced_By_Nameof_Is_Live()
    {
        var (
            index,
            type)
            = IndexForType(
                """class C { private void M(){} public string Use() => nameof(M); }""",
                "C");

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "M",
                            type)));
    }

    [Fact]
    public void A_Method_Referenced_Nowhere_Is_Dead()
    {
        var (
            index,
            type)
            = IndexForType(
                "class C { private void M(){} public void Use(){} }",
                "C");

        Assert
            .False(
                index
                    .IsLive(
                        MethodNamed(
                            "M",
                            type)));
    }

    [Fact]
    public void A_Method_Referenced_Only_By_A_Dead_Private_Method_Is_Dead()
    {
        // THE KEY CLUSTER CASE. A() calls B(); neither is referenced from any live anchor.
        // A flat presence index would see B as "referenced by A" and wrongly keep it. The
        // reachability closure has no live anchor reaching either, so BOTH are dead.
        var (
            index,
            type)
            = IndexForType(
                "class C { private void A(){ B(); } private void B(){} public void Use(){} }",
                "C");

        Assert
            .False(
                index
                    .IsLive(
                        MethodNamed(
                            "A",
                            type)));

        Assert
            .False(
                index
                    .IsLive(
                        MethodNamed(
                            "B",
                            type)));
    }

    [Fact]
    public void A_Method_Used_Only_From_A_Generated_Tree_Is_Live()
    {
        // #150: a generated partial (a second tree with a distinct path) referencing M is part
        // of the whole-compilation walk, so M is anchored live and kept.
        var (
            index,
            type)
            = IndexForTwoTreeType(
                generated: "partial class C { public void G(){ M(); } }",
                handWritten: "partial class C { private void M(){} }",
                typeName: "C");

        Assert
            .True(
                index
                    .IsLive(
                        MethodNamed(
                            "M",
                            type)));
    }

    private static (CompilationUsageIndex Index, INamedTypeSymbol Type) IndexForTwoTreeType(
        string generated,
        string handWritten,
        string typeName)
    {
        var (
            compilation,
            declaringTree)
            = TwoTreeCompilation(
                declaringSource: handWritten,
                otherSource: generated);

        return (
            CompilationUsageIndex
                .ForCompilation(
                    compilation),
            TypeNamedIn(
                compilation,
                declaringTree,
                typeName));
    }

    private static (CSharpCompilation Compilation, SyntaxTree DeclaringTree) TwoTreeCompilation(
        string declaringSource,
        string otherSource)
    {
        var declaringTree
            = CSharpSyntaxTree
                .ParseText(
                    declaringSource,
                    options: DocCommentParseOptions(),
                    path: "/proj/C.cs");

        var otherTree
            = CSharpSyntaxTree
                .ParseText(
                    otherSource,
                    options: DocCommentParseOptions(),
                    path: "/proj/obj/generated/C.g.cs");

        return (
            CompilationOf(
                declaringTree,
                otherTree),
            declaringTree);
    }

    [Fact]
    public void Only_The_Unused_Overload_Is_Dead()
    {
        // M(int) is called; M(string) is not. They are DISTINCT symbols, so the reachability
        // closure marks only the int overload live and the string overload dead.
        var (
            index,
            type)
            = IndexForType(
                """class C { private void M(int x){} private void M(string s){} public void Use(){ M(1); } }""",
                "C");

        Assert
            .True(
                index
                    .IsLive(
                        OverloadWithParameterType(
                            "M",
                            "Int32",
                            type)));

        Assert
            .False(
                index
                    .IsLive(
                        OverloadWithParameterType(
                            "M",
                            "String",
                            type)));
    }

    private static IMethodSymbol OverloadWithParameterType(
        string name,
        string parameterTypeName,
        INamedTypeSymbol type)
        => type
            .GetMembers(
                name)
            .OfType<IMethodSymbol>()
            .Single(
                method =>
                    method.Parameters.Single().Type.Name == parameterTypeName);

    [Fact]
    public void The_Index_Is_Memoized_Per_Compilation()
    {
        // The reachability walk is the expensive part; it is computed once per Compilation and
        // reused across every file. Two requests for the same compilation return the same object.
        var (
            compilation,
            _)
            = TwoTreeCompilation(
                "class C { private void M(){} public void Use(){ M(); } }",
                "class D {}");

        Assert
            .Same(
                CompilationUsageIndex
                    .ForCompilation(
                        compilation),
                CompilationUsageIndex
                    .ForCompilation(
                        compilation));
    }
}
