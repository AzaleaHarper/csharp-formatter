using System;
using System.Collections.Generic;
using System.Linq;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeParametersRewriterTests
{
    [Fact]
    public void Alphabetizes_Private_Method_Params()
    {
        const string source = "class C { private void F(int z, int a, int m) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int m,\s*int z\)", output);
    }

    [Fact]
    public void Alphabetizes_Public_Method_Params()
    {
        const string source = "class C { public void F(int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int z\)", output);
    }

    [Fact]
    public void Alphabetizes_Public_Constructor_Params()
    {
        const string source = "class C { public C(int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"C\(int a,\s*int z\)", output);
    }

    [Fact]
    public void Standalone_Public_Method_Self_Reorders()
    {
        const string source = "class C { public void F(int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int z\)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Virtual_Method_And_Override_Get_Same_Permutation()
    {
        const string source = """
            class B { public virtual void F(int z, int a) { } }
            class C : B { public override void F(int z, int a) { } }
            """;
        string output = Rewrite(source);
        // Both the virtual root and its override take the root's permutation,
        // so the family stays signature-consistent and compiles.
        Assert.Matches(@"virtual void F\(int a,\s*int z\)", output);
        Assert.Matches(@"override void F\(int a,\s*int z\)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Virtual_Method_And_Override_Stay_Consistent_When_Override_Has_Different_Names()
    {
        // The override's parameter names differ from the root's; an independent sort
        // would land on a different order. The root permutation keeps them matching.
        const string source = """
            class B { public virtual void F(int z, int a) { } }
            class C : B { public override void F(int beta, int alpha) { } }
            """;
        string output = Rewrite(source);
        // Root sorts a, z → permutation swaps the two slots → override becomes alpha, beta
        // (its slot-0 'beta' and slot-1 'alpha' are swapped to slots 1 and 0).
        Assert.Matches(@"virtual void F\(int a,\s*int z\)", output);
        Assert.Matches(@"override void F\(int alpha,\s*int beta\)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Abstract_Method_And_Override_Get_Same_Permutation()
    {
        const string source = """
            abstract class B { public abstract void F(int z, int a); }
            class C : B { public override void F(int z, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Matches(@"abstract void F\(int a,\s*int z\)", output);
        Assert.Matches(@"override void F\(int a,\s*int z\)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Virtual_Interface_Implementation_And_Its_Override_All_Track_Interface_Member()
    {
        // B.Bar is virtual AND implicitly implements IFoo.Bar; D.Bar overrides B.Bar.
        // The override resolves to the interface member only via a fixpoint: walking
        // the override chain to B.Bar and then crossing into IFoo.Bar. A single pass
        // roots the override on the virtual base (FindImplementationForInterfaceMember
        // returns the original virtual declaration, never an override) — diverging
        // from the rest of the family and producing CS0115.
        //
        // The interface member's parameters are ALREADY alphabetical (a, z) — its
        // permutation is the identity. The virtual base's parameters are reversed
        // (z, a) — its permutation is a swap. A single-pass root computation roots
        // the override on the virtual base (the swap) while the base itself roots
        // on the interface member (the identity), so the override diverges and the
        // result fails to compile (CS0115). Only a fixpoint makes every member root
        // on IFoo.Bar and take the identity permutation.
        const string source = """
            interface IFoo { void Bar(int a, int z); }
            class B : IFoo { public virtual void Bar(int z, int a) { } }
            class D : B { public override void Bar(int z, int a) { } }
            """;
        string output = Rewrite(source);
        // Root IFoo.Bar is already sorted -> identity permutation -> nobody moves.
        Assert.Matches(@"void Bar\(int a,\s*int z\);", output);
        Assert.Matches(@"virtual void Bar\(int z,\s*int a\)", output);
        Assert.Matches(@"override void Bar\(int z,\s*int a\)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Partial_Method_Parts_Get_Same_Permutation()
    {
        const string source = """
            partial class C
            {
                partial void F(int z, int a);
                partial void F(int z, int a) { }
            }
            """;
        string output = Rewrite(source);
        Assert.Contains("partial void F(int a, int z);", output);
        Assert.Contains("partial void F(int a, int z) { }", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Explicit_Interface_Implementation_Tracks_Interface_Member()
    {
        const string source = """
            interface IFoo { void Bar(int z, int a); }
            class C : IFoo { void IFoo.Bar(int z, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Matches(@"void Bar\(int a,\s*int z\)", output);
        Assert.Matches(@"void IFoo\.Bar\(int a,\s*int z\)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Implicit_Interface_Implementation_Tracks_Interface_Member()
    {
        const string source = """
            interface IFoo { void Bar(int z, int a); }
            class C : IFoo { public void Bar(int z, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Matches(@"void Bar\(int a,\s*int z\)", output);
        Assert.Matches(@"public void Bar\(int a,\s*int z\)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Implicit_Implementation_Inherited_Via_Base_Class_Tracks_Interface_Member()
    {
        // C satisfies IFoo.Bar through a method inherited from base class B.
        const string source = """
            interface IFoo { void Bar(int z, int a); }
            class B { public void Bar(int z, int a) { } }
            class C : B, IFoo { }
            """;
        string output = Rewrite(source);
        Assert.Matches(@"void Bar\(int a,\s*int z\)", output);
        Assert.Matches(@"public void Bar\(int a,\s*int z\)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Interface_Member_And_Implementation_Stay_Consistent_Across_Files()
    {
        // Interface in one file, implementer in another — the file-set compilation
        // resolves the root to a source symbol so both get the same permutation.
        const string interfaceSource = "public interface IFoo { void Bar(int z, int a); }";
        const string implementerSource =
            "public class C : IFoo { public void Bar(int beta, int alpha) { } }";

        (string rewrittenInterface, string rewrittenImplementer) =
            RewriteTwoTrees(interfaceSource, implementerSource);

        Assert.Matches(@"void Bar\(int a,\s*int z\)", rewrittenInterface);
        // Root permutation swaps slots → implementer's beta, alpha become alpha, beta.
        Assert.Matches(@"void Bar\(int alpha,\s*int beta\)", rewrittenImplementer);
        AssertCompiles(rewrittenInterface, rewrittenImplementer);
    }

    [Fact]
    public void Method_Overriding_External_Base_Is_Skipped()
    {
        // object.Equals lives in metadata — its root is not in source, so the
        // override must be left alone (reordering would not match the base).
        const string source = """
            class C { public override bool Equals(object obj) => false; }
            """;
        string output = Rewrite(source);
        Assert.Contains("Equals(object obj)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Method_Implementing_External_Interface_Is_Skipped()
    {
        // IComparable<int>.CompareTo lives in metadata — skip the implementer.
        const string source = """
            using System;
            class C : IComparable<int> { public int CompareTo(int other) => 0; }
            """;
        string output = Rewrite(source);
        Assert.Contains("CompareTo(int other)", output);
        AssertCompiles(output);
    }

    [Fact]
    public void Leaves_Record_Primary_Constructor_Alone()
    {
        const string source = "record R(int z, int a);";
        string output = Rewrite(source);
        Assert.Contains("record R(int z, int a)", output);
    }

    [Fact]
    public void Pins_Cancellation_Token_Last()
    {
        const string source = """
            using System.Threading;
            class C { public void F(CancellationToken ct, int b, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int b,\s*CancellationToken ct\)", output);
    }

    [Fact]
    public void Pins_Params_Last()
    {
        const string source = "class C { public void F(int b, params int[] xs) { } }";
        string output = Rewrite(source);
        Assert.Contains("F(int b, params int[] xs)", output);
    }

    [Fact]
    public void Pins_Optional_Parameter_To_Tail()
    {
        const string source = "class C { public void F(int z, int a = 1) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(int z,\s*int a = 1\)", output);
    }

    [Fact]
    public void Pins_This_Extension_Parameter_First()
    {
        const string source = "static class C { public static void F(this int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(this int z,\s*int a\)", output);
    }

    private static string Rewrite(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var model = SemanticModelProvider.ForSingleTree(tree);
        return new AlphabetizeParametersRewriter(model).Visit(tree.GetRoot())!.ToFullString();
    }

    /// <summary>
    /// Rewrites two source files that share one file-set compilation, so a signature
    /// family spanning both trees resolves its root to a source symbol.
    /// </summary>
    private static (string First, string Second) RewriteTwoTrees(
        string firstSource,
        string secondSource)
    {
        var firstTree = CSharpSyntaxTree.ParseText(firstSource);
        var secondTree = CSharpSyntaxTree.ParseText(secondSource);
        var compilation = FileSetCompilation.Create([firstTree, secondTree]);

        string Rewritten(SyntaxTree tree)
            => new AlphabetizeParametersRewriter(compilation.GetSemanticModel(tree))
                .Visit(tree.GetRoot())!.ToFullString();

        return (Rewritten(firstTree), Rewritten(secondTree));
    }

    /// <summary>
    /// Asserts the rewritten source files compile together with no errors — in
    /// particular no CS0535 / CS0539 (missing/mismatched interface or override member),
    /// which is what an inconsistent family reorder would produce.
    /// </summary>
    private static void AssertCompiles(params string[] sources)
    {
        var compilation = CSharpCompilation.Create(
            "AlphabetizeParametersTests",
            sources.Select(source => CSharpSyntaxTree.ParseText(source)),
            PlatformReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var errors = compilation.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.True(
            errors.Count == 0,
            "rewritten code must compile; errors: "
                + string.Join("; ", errors.Select(diagnostic => diagnostic.ToString())));
    }

    private static IReadOnlyList<MetadataReference> PlatformReferences
    {
        get
        {
            string trustedPlatformAssemblies =
                (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
            return trustedPlatformAssemblies
                .Split(System.IO.Path.PathSeparator)
                .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
                .ToList();
        }
    }
}
