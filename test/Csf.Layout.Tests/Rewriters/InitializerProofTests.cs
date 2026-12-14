using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// <see cref="InitializerProof"/> proves from the compiled code that an initializer runs no
/// code (spec § 4.7, initialization order): what its value evaluates, and the conversion of
/// that value to the member's type. Each case is a member of <see cref="Source"/>.
/// </summary>
public sealed class InitializerProofTests
{
    private const string Source
        = """
            using System;
            using System.Collections.Generic;

            public enum Level { Low, High }

            public static class Limits
            {
                public const int Max = 10;
                public static readonly int Shared = 3;
                public static int Compute() => 1;
            }

            public struct Amount
            {
                public static implicit operator Amount(string text) => default;
            }

            public class TypeName
            {
                public static implicit operator TypeName(Type type) => new();
            }

            public class Probe
            {
                private List<int> nullIntoClass = null!;
                private Type typeOfIntoType = typeof(Probe);
                private object typeOfIntoObject = typeof(Probe);
                private static Type s_staticTypeOf = typeof(Probe);
                public List<int> Items { get; set; } = null!;
                private Level enumMember = Level.High;
                private int constOfOtherType = Limits.Max;
                private string emptyString = string.Empty;
                private string emptyStringByTypeName = String.Empty;
                private string constantConcatenation = "a" + "b";
                private Func<int> lambda = () => Limits.Compute();
                private int[] array = new int[] { 1, -2 };
                private Type[] typeArray = new Type[] { typeof(int), typeof(string) };
                private int? nullable = null;
                private object boxed = 1;
                private decimal fromInt = 1;
                private TypeName typeOfIntoUserConversion = typeof(Probe);
                private Amount stringIntoUserConversion = "text";
                private Amount nullIntoUserConversion = null;
                private int staticOfOtherType = Limits.Shared;
                private Func<int> methodGroup = Limits.Compute;
                private List<int> constructed = new();
                private int[] collection = [];
                private int called = Limits.Compute();
                private Missing unresolved = null!;
            }
            """;

    [Theory]
    [InlineData(
        "null!",
        true)]
    [InlineData(
        "typeof(C)",
        true)]
    [InlineData(
        "Level.High",
        true)]
    [InlineData(
        "nameof(C)",
        true)]
    [InlineData(
        "-(1 + 2)",
        true)]
    [InlineData(
        "(object)1",
        true)]
    [InlineData(
        "flag ? 1 : 2",
        true)]
    [InlineData(
        "new[] { 1, 2 }",
        true)]
    [InlineData(
        "() => Limits.Compute()",
        true)]
    [InlineData(
        "new()",
        false)]
    [InlineData(
        "new List<int> { 1 }",
        false)]
    [InlineData(
        "Limits.Compute()",
        false)]
    [InlineData(
        "[]",
        false)]
    [InlineData(
        "$\"{Limits.Max}\"",
        false)]
    [InlineData(
        "(1, 2)",
        false)]
    [InlineData(
        "items[0]",
        false)]
    public void Binds_Only_An_Initializer_Whose_Syntax_A_Proof_Could_Accept(
        string initializer,
        bool mayBeProvable)
        => Assert
            .Equal(
                mayBeProvable,
                InitializerProof
                    .MayBeProvable(
                        CSharpSyntaxTree
                            .ParseText(
                                $"class C {{ object f = {initializer}; }}")
                            .GetRoot()
                            .DescendantNodes()
                            .OfType<FieldDeclarationSyntax>()
                            .Single()));

    // A user-defined conversion, a read of another type's static field (which can run its
    // static constructor), a method group, a constructor, a collection expression, a call,
    // and a type the compilation cannot resolve.
    [Theory]
    [InlineData("typeOfIntoUserConversion")]
    [InlineData("stringIntoUserConversion")]
    [InlineData("nullIntoUserConversion")]
    [InlineData("staticOfOtherType")]
    [InlineData("methodGroup")]
    [InlineData("constructed")]
    [InlineData("collection")]
    [InlineData("called")]
    [InlineData("unresolved")]
    public void Does_Not_Prove_An_Initializer_That_May_Run_Code(
        string member)
        => Assert
            .False(
                Proves(
                    member));

    [Theory]
    [InlineData("nullIntoClass")]
    [InlineData("typeOfIntoType")]
    [InlineData("typeOfIntoObject")]
    [InlineData("s_staticTypeOf")]
    [InlineData("Items")]
    [InlineData("enumMember")]
    [InlineData("constOfOtherType")]
    [InlineData("emptyString")]
    [InlineData("emptyStringByTypeName")]
    [InlineData("constantConcatenation")]
    [InlineData("lambda")]
    [InlineData("array")]
    [InlineData("typeArray")]
    [InlineData("nullable")]
    [InlineData("boxed")]
    [InlineData("fromInt")]
    public void Proves_An_Initializer_That_Runs_No_Code(
        string member)
        => Assert
            .True(
                Proves(
                    member));

    private static bool Proves(
        string member)
    {
        var (
            compilation,
            tree)
            = Compilation();

        var declaration
            = tree
                .GetRoot()
                .DescendantNodes()
                .OfType<MemberDeclarationSyntax>()
                .Single(
                    candidate =>
                        candidate switch
                        {
                            FieldDeclarationSyntax field =>
                                field
                                    .Declaration
                                    .Variables
                                    .Any(
                                        variable =>
                                            variable
                                                .Identifier
                                                .ValueText
                                                == member),
                            PropertyDeclarationSyntax property =>
                                property.Identifier.ValueText == member,
                            _ => false,
                        });

        return InitializerProof
            .RunsNoCode(
                compilation
                    .GetSemanticModel(
                        tree),
                declaration);
    }

    // The cases are what they claim: the probe compiles but for the type it leaves
    // unresolved on purpose.
    [Fact]
    public void The_Probe_Compiles_But_For_Its_Unresolved_Type()
        => Assert
            .Equal(
                [
                    "CS0246"
                ],
                Compilation()
                    .Compilation
                    .GetDiagnostics()
                    .Where(
                        diagnostic =>
                            diagnostic.Severity == DiagnosticSeverity.Error)
                    .Select(diagnostic => diagnostic.Id)
                    .ToArray());

    private static (CSharpCompilation Compilation, SyntaxTree Tree) Compilation()
    {
        var tree
            = CSharpSyntaxTree
                .ParseText(
                    Source);

        return (
            CSharpCompilation
                .Create(
                    assemblyName: "InitializerProofProbe",
                    syntaxTrees: [
                        tree
                    ],
                    references: [
                        MetadataReference
                            .CreateFromFile(
                                typeof(object)
                                    .Assembly
                                    .Location)
                    ],
                    options: new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary,
                        nullableContextOptions: NullableContextOptions.Enable)),
            tree);
    }
}
