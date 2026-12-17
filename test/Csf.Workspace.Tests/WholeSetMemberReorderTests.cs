using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Tests for the whole-set member-reorder pre-pass: it applies the § 7 kind
/// grouping and the newspaper rule to every type body, deciding signature-family
/// ownership against the WHOLE file set — a family member is reordered when its
/// family root is in the set even if that root lives in another file.
/// </summary>
public sealed class WholeSetMemberReorderTests
{
    private static IReadOnlyList<MetadataReference> PlatformReferences
    {
        get
        {
            var trustedPlatformAssemblies
                = (string)AppContext
                    .GetData(
                        "TRUSTED_PLATFORM_ASSEMBLIES")!;

            return trustedPlatformAssemblies
                .Split(
                    Path.PathSeparator)
                .Select(
                    path => (MetadataReference)MetadataReference
                        .CreateFromFile(
                            path))
                .ToList();
        }
    }

    [Fact]
    public void Groups_Members_In_Newspaper_Kind_Order()
    {
        const string source
            = """
            class C
            {
                public void M() { }
                public int P { get; set; }
                private int _f;
                public C() { }
                private const int K = 1;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .True(
                Before(
                    "const int K",
                    "_f",
                    output));

        Assert
            .True(
                Before(
                    "_f",
                    "public C()",
                    output));

        Assert
            .True(
                Before(
                    "public C()",
                    "int P",
                    output));

        Assert
            .True(
                Before(
                    "int P",
                    "void M()",
                    output));
    }

    [Fact]
    public void Leaves_A_Cross_Referencing_Initializer_Type_Untouched()
    {
        const string source
            = """class C { private int _b = _a; private int _a = 1; }""";

        var output
            = RunSingle(
                source);

        Assert
            .True(
                Before(
                    "_b",
                    "_a",
                    output));
    }

    // --- harness -----------------------------------------------------------------------
    private static bool Before(
        string first,
        string second,
        string text)
        => text
            .IndexOf(
                first,
                StringComparison.Ordinal)
            < text
                .IndexOf(
                    second,
                    StringComparison.Ordinal);

    // ToString overrides System.Object.ToString, whose family lives in metadata: it orders
    // like any other exposed method, its helper after it.
    [Fact]
    public void Orders_A_Member_Whose_Root_Is_External_Like_Any_Other()
    {
        const string source
            = """
            class C
            {
                public void Zed() { }
                private string Describe() => "c";
                public override string ToString() => Describe();
                public void Abc() { }
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "ToString",
                    "Describe",
                    "Zed"
                ],
                MethodOrder(
                    RunSingle(
                        source)));
    }

    [Fact]
    public void Places_Private_Helper_After_Its_Caller()
    {
        const string source
            = """
            class C
            {
                public void A() { Helper(); }
                public void B() { }
                private void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "B"
                ],
                MethodOrder(
                    RunSingle(
                        source)));
    }

    private static string RunSingle(
        string source)
    {
        var input
            = new[]
            {
                new WholeSetMemberReorder.FileText(
                    "a.cs",
                    source)
            };

        return WholeSetMemberReorder
            .Run(
                input)[0]
            .Source;
    }

    [Fact]
    public void Reorders_A_Family_Whose_Root_Lives_In_Another_File_Of_The_Set()
    {
        // IFoo is declared in one file, its implementer C in another — the whole
        // family is in the set, so C.Bar is owned and joins the newspaper order.
        const string interfaceFile
            = "public interface IFoo { void Bar(); }";

        const string implementerFile
            = """
            public class C : IFoo
            {
                public void Zed() { }
                public void Bar() { }
            }
            """;

        (
            _,
            string rewrittenImplementer)
            = RunTwo(
                interfaceFile,
                implementerFile);

        // Bar and Zed are both entry points — owned — so they alphabetize.
        Assert
            .Equal(
                [
                    "Bar",
                    "Zed"
                ],
                MethodOrder(
                    rewrittenImplementer));
    }

    private static string[] MethodOrder(
        string output)
        => CSharpSyntaxTree
            .ParseText(
                output)
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(
                method => method
                    .Identifier
                    .ValueText)
            .ToArray();

    [Fact]
    public void The_Reordered_Set_Still_Compiles()
    {
        const string fileA
            = """
            public interface IShape { double Area(); }
            """;

        const string fileB
            = """
            public class Square : IShape
            {
                private double _side;
                public Square(double side) { _side = side; }
                public double Area() => _side * _side;
                public override string ToString() => "square";
            }
            """;

        (
            string rewrittenA,
            string rewrittenB)
            = RunTwo(
                fileA,
                fileB);

        AssertCompiles(
            rewrittenA,
            rewrittenB);
    }

    private static (string First, string Second) RunTwo(
        string first,
        string second)
    {
        var input
            = new[]
            {
                new WholeSetMemberReorder.FileText(
                    "first.cs",
                    first),
                new WholeSetMemberReorder.FileText(
                    "second.cs",
                    second),
            };

        var output
            = WholeSetMemberReorder
                .Run(
                    input);

        return (
            output[0]
                .Source,
            output[1]
                .Source);
    }

    private static void AssertCompiles(
        params string[] sources)
    {
        var cSharpCompilation
            = CSharpCompilation
                .Create(
                    "WholeSetMemberReorderTests",
                    sources
                        .Select(
                            source => CSharpSyntaxTree
                                .ParseText(
                                    source)),
                    PlatformReferences,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        var errors
            = cSharpCompilation
                .GetDiagnostics()
                .Where(
                    diagnostic => diagnostic
                        .Severity
                        == DiagnosticSeverity.Error)
                .ToList();

        Assert
            .True(
                errors.Count == 0,
                "rewritten code must compile; errors: "
                    + string
                        .Join(
                            "; ",
                            errors
                                .Select(
                                    diagnostic => diagnostic
                                        .ToString())));
    }
}
