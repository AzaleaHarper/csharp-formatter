using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Tests for the whole-set member-reorder pre-pass: it applies the § 4.7 kind
/// grouping and the newspaper rule to every type body, deciding signature-family
/// ownership against the WHOLE file set — a family member is reordered when its
/// family root is in the set even if that root lives in another file.
/// </summary>
public sealed class WholeSetMemberReorderTests
{
    [Fact]
    public void Groups_Members_In_Newspaper_Kind_Order()
    {
        const string source = """
            class C
            {
                public void M() { }
                public int P { get; set; }
                private int _f;
                public C() { }
                private const int K = 1;
            }
            """;
        string output = RunSingle(source);
        Assert.True(Before(output, "const int K", "_f"));
        Assert.True(Before(output, "_f", "public C()"));
        Assert.True(Before(output, "public C()", "int P"));
        Assert.True(Before(output, "int P", "void M()"));
    }

    [Fact]
    public void Places_Private_Helper_After_Its_Caller()
    {
        const string source = """
            class C
            {
                public void A() { Helper(); }
                public void B() { }
                private void Helper() { }
            }
            """;
        Assert.Equal(["A", "Helper", "B"], MethodOrder(RunSingle(source)));
    }

    [Fact]
    public void Reorders_A_Family_Whose_Root_Lives_In_Another_File_Of_The_Set()
    {
        // IFoo is declared in one file, its implementer C in another — the whole
        // family is in the set, so C.Bar is owned and joins the newspaper order.
        const string interfaceFile = "public interface IFoo { void Bar(); }";
        const string implementerFile = """
            public class C : IFoo
            {
                public void Zed() { }
                public void Bar() { }
            }
            """;
        (_, string rewrittenImplementer) = RunTwo(interfaceFile, implementerFile);
        // Bar and Zed are both entry points — owned — so they alphabetize.
        Assert.Equal(["Bar", "Zed"], MethodOrder(rewrittenImplementer));
    }

    [Fact]
    public void Leaves_A_Family_Member_In_Place_When_The_Root_Is_External()
    {
        // ToString overrides System.Object.ToString — the family root is in
        // metadata, not the set, so the override is pinned to its original slot.
        const string source = """
            class C
            {
                public void Zed() { }
                public override string ToString() => "c";
                public void Abc() { }
            }
            """;
        Assert.Equal(["Abc", "ToString", "Zed"], MethodOrder(RunSingle(source)));
    }

    [Fact]
    public void Leaves_A_Cross_Referencing_Initializer_Type_Untouched()
    {
        const string source = "class C { private int _b = _a; private int _a = 1; }";
        string output = RunSingle(source);
        Assert.True(Before(output, "_b", "_a"));
    }

    [Fact]
    public void The_Reordered_Set_Still_Compiles()
    {
        const string fileA = """
            public interface IShape { double Area(); }
            """;
        const string fileB = """
            public class Square : IShape
            {
                private double _side;
                public Square(double side) { _side = side; }
                public double Area() => _side * _side;
                public override string ToString() => "square";
            }
            """;
        (string rewrittenA, string rewrittenB) = RunTwo(fileA, fileB);
        AssertCompiles(rewrittenA, rewrittenB);
    }

    // --- harness -----------------------------------------------------------------------

    private static bool Before(string text, string first, string second)
        => text.IndexOf(first, StringComparison.Ordinal)
            < text.IndexOf(second, StringComparison.Ordinal);

    private static string[] MethodOrder(string output)
        => CSharpSyntaxTree.ParseText(output).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(method => method.Identifier.ValueText)
            .ToArray();

    private static string RunSingle(string source)
    {
        var input = new[] { new WholeSetMemberReorder.FileText("a.cs", source) };
        return WholeSetMemberReorder.Run(input)[0].Source;
    }

    private static (string First, string Second) RunTwo(string first, string second)
    {
        var input = new[]
        {
            new WholeSetMemberReorder.FileText("first.cs", first),
            new WholeSetMemberReorder.FileText("second.cs", second),
        };
        IReadOnlyList<WholeSetMemberReorder.FileText> output = WholeSetMemberReorder.Run(input);
        return (output[0].Source, output[1].Source);
    }

    private static void AssertCompiles(params string[] sources)
    {
        var compilation = CSharpCompilation.Create(
            "WholeSetMemberReorderTests",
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
                .Split(Path.PathSeparator)
                .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
                .ToList();
        }
    }
}
