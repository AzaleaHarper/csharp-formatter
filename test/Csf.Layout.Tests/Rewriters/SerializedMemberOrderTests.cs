using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// The member reorder keeps a serialized type's properties and fields in the order written:
/// a type that carries a serializer's attribute, or one the loaded workspace names
/// (<see cref="SerializedMemberOrder"/>, <see cref="MemberOrderKey"/>). A type whose
/// serialized members all have an explicit order sorts like any other.
/// </summary>
public sealed class SerializedMemberOrderTests
{
    // The whole type stays as written, its private field and methods included: a type that
    // keeps its written member order keeps it entirely, which the report line says.
    [Fact]
    public void A_Kept_Type_Keeps_Its_Other_Members_In_Place_Too()
    {
        const string source
            = """class D { public void M() { } [JsonPropertyName("z")] public int Z { get; set; } public int A { get; set; } private int _b; }""";

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    // Private members do not count as serialized: when the sort leaves the serialized order
    // alone, the type sorts.
    [Fact]
    public void A_Private_Field_Does_Not_Pin_A_Serialized_Type()
    {
        var output
            = Rewrite(
                """class D { [JsonPropertyName("a")] public int A { get; set; } public int Z { get; set; } private int _b; }""");

        Assert
            .True(
                output
                    .IndexOf(
                        "_b",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            "int A",
                            StringComparison.Ordinal),
                output);

        Assert
            .True(
                output
                    .IndexOf(
                        "int A",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            "int Z",
                            StringComparison.Ordinal),
                output);
    }

    [Fact]
    public void A_Type_The_Workspace_Names_Still_Sorts_Its_Methods_When_Its_Serialized_Members_Stay()
    {
        var output
            = Rewrite(
                "class D { public void Z() { } public int A { get; set; } }",
                new Dictionary<string, string>
                {
                    ["D"] = "a serializer reads it",
                });

        Assert
            .True(
                output
                    .IndexOf(
                        "int A",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            "void Z",
                            StringComparison.Ordinal),
                output);
    }

    [Theory]
    [InlineData("""class D { [JsonPropertyName("z")] public int Z { get; set; } public int A { get; set; } }""")]
    [InlineData("""class D { [System.Text.Json.Serialization.JsonPropertyName("z")] public int Z { get; set; } public int A { get; set; } }""")]
    [InlineData("""class D { [JsonProperty("z")] public int Z { get; set; } public int A { get; set; } }""")]
    [InlineData("[DataContract] class D { [DataMember] public int Z; [DataMember] public int A; }")]
    [InlineData("""[XmlRoot("d")] public class D { public int Z { get; set; } public int A { get; set; } }""")]
    [InlineData("""class D { [XmlElement("z")] public int Z { get; set; } public int A { get; set; } }""")]
    [InlineData("[MessagePackObject(keyAsPropertyName: true)] class D { public int Z { get; set; } public int A { get; set; } }")]
    [InlineData("[ProtoContract] class D { public int Z { get; set; } public int A { get; set; } }")]
    [InlineData("""class D { [BsonElement("z")] public int Z { get; set; } public int A { get; set; } }""")]
    [InlineData("record D { [JsonInclude] public int Z { get; set; } public int A { get; set; } }")]
    [InlineData("""struct D { [JsonPropertyName("z")] public int Z { get; set; } public int A { get; set; } }""")]
    [InlineData("""class D { [JsonProperty("z")] public int Z { get; set; } [JsonProperty(Order = 1)] public int A { get; set; } }""")]
    [InlineData("class D { [JsonPropertyName(\"z\")] public int Z; internal int A; }")]
    public void Keeps_A_Serialized_Type_As_Written_When_The_Sort_Would_Move_A_Serialized_Member(
        string source)
    {
        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Theory]
    [InlineData(
        "namespace N { class D { public int Z { get; set; } public int A { get; set; } } }",
        "N.D")]
    [InlineData(
        "namespace N; class D { public int Z { get; set; } public int A { get; set; } }",
        "N.D")]
    [InlineData(
        "class D { public int Z { get; set; } public int A { get; set; } }",
        "D")]
    [InlineData(
        "namespace A.B { class Outer { class Inner<T> { public int Z { get; set; } public int A { get; set; } } } }",
        "A.B.Outer+Inner`1")]
    [InlineData(
        "namespace N { partial class D { public int Z { get; set; } public int A { get; set; } } }",
        "N.D")]
    [InlineData(
        "interface I { int Z { get; } int A { get; } }",
        "I")]
    public void Keeps_A_Type_The_Workspace_Names_As_Written(
        string source,
        string key)
    {
        Assert
            .Equal(
                source,
                Rewrite(
                    source,
                    new Dictionary<string, string>
                    {
                        [key] = "a serializer reads it",
                    }));

        Assert
            .NotEqual(
                source,
                Rewrite(
                    source,
                    new Dictionary<string, string>
                    {
                        [$"{key}Other"] = "a serializer reads it",
                    }));
    }

    [Fact]
    public void Reports_A_Kept_Type_The_Sort_Would_Have_Changed_And_No_Other()
    {
        var root
            = CSharpSyntaxTree
                .ParseText(
                    """
                    namespace N
                    {
                        class Kept { [JsonPropertyName("z")] public int Z { get; set; } public int A { get; set; } }
                        class Ordered { [JsonPropertyName("a")] public int A { get; set; } public int Z { get; set; } }
                        class Plain { public int Z { get; set; } public int A { get; set; } }
                        class Named { public int Z { get; set; } public int A { get; set; } }
                    }
                    """)
                .GetRoot();

        var notes
            = MemberReorderRewriter
                .KeptTypeNotes(
                    root,
                    new Dictionary<string, string>
                    {
                        ["N.Named"]
                            = "System.Text.Json.JsonSerializer.Serialize reads it (Program.cs:3)",
                    });

        Assert
            .Collection(
                notes,
                note =>
                    Assert
                        .StartsWith(
                            "3: Kept keeps its written member order because it carries [JsonPropertyName]; give its 2 serialized members an explicit order",
                            note),
                note =>
                    Assert
                        .StartsWith(
                            "6: Named keeps its written member order because System.Text.Json.JsonSerializer.Serialize reads it (Program.cs:3); give its 2 serialized members",
                            note));
    }

    [Theory]
    [InlineData("class D { public int Z { get; set; } public int A { get; set; } }")]
    [InlineData("class D { [JsonPropertyOrder(2)] public int Z { get; set; } [JsonPropertyOrder(1)] public int A { get; set; } }")]
    [InlineData("class D { [JsonProperty(Order = 2)] public int Z { get; set; } [JsonProperty(Order = 1)] public int A { get; set; } }")]
    [InlineData("[DataContract] class D { [DataMember(Order = 2)] public int Z { get; set; } [DataMember(Order = 1)] public int A { get; set; } }")]
    [InlineData("class D { [XmlElement(Order = 2)] public int Z { get; set; } [XmlElement(Order = 1)] public int A { get; set; } }")]
    [InlineData("[MessagePackObject] class D { [Key(1)] public int Z { get; set; } [Key(0)] public int A { get; set; } }")]
    [InlineData("[ProtoContract] class D { [ProtoMember(2)] public int Z { get; set; } [ProtoMember(1)] public int A { get; set; } }")]
    [InlineData("class D { [Index(1)] public int Z { get; set; } [Index(0)] public int A { get; set; } }")]
    [InlineData("class D { [Key] public int Z { get; set; } public int A { get; set; } }")]
    [InlineData("""class D { [JsonIgnore] public int Z { get; set; } [JsonPropertyName("a")] public int A { get; set; } }""")]
    [InlineData("class D { [JsonConverter(typeof(C))] public int Z { get; set; } public static int A { get; set; } }")]
    public void Sorts_A_Type_Whose_Serialized_Order_The_Sort_Keeps(
        string source)
    {
        var output
            = Rewrite(
                source);

        Assert
            .NotEqual(
                source,
                output);

        Assert
            .True(
                output
                    .IndexOf(
                        "int A",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            "int Z",
                            StringComparison.Ordinal),
                output);
    }

    private static string Rewrite(
        string source,
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes = null)
        => new MemberReorderRewriter(
            keptMemberOrderTypes)
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();

    [Theory]
    [InlineData(
        "namespace A.B { class Outer { class Inner<T> { } } }",
        "Inner",
        "A.B.Outer+Inner`1")]
    [InlineData(
        "namespace A.B; class Outer<T> { class Inner { } }",
        "Inner",
        "A.B.Outer`1+Inner")]
    [InlineData(
        "namespace A { namespace B.C { struct S { } } }",
        "S",
        "A.B.C.S")]
    [InlineData(
        "record R<T, U>(T Item, U Other);",
        "R",
        "R`2")]
    [InlineData(
        "interface I { }",
        "I",
        "I")]
    public void The_Key_Of_A_Declaration_Is_The_Key_Of_Its_Symbol(
        string source,
        string name,
        string expected)
    {
        var tree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var compilation
            = CSharpCompilation
                .Create(
                    "keys",
                    [
                        tree
                    ],
                    [
                        MetadataReference
                            .CreateFromFile(
                                typeof(object)
                                    .Assembly
                                    .Location)
                    ]);

        var declaration
            = tree
                .GetRoot()
                .DescendantNodes()
                .OfType<BaseTypeDeclarationSyntax>()
                .Single(
                    type =>
                        type.Identifier.ValueText == name);

        var symbol
            = compilation
                .GetSemanticModel(
                    tree)
                .GetDeclaredSymbol(
                    declaration)!;

        Assert
            .Equal(
                expected,
                MemberOrderKey
                    .Of(
                        declaration));

        Assert
            .Equal(
                expected,
                MemberOrderKey
                    .Of(
                        symbol));

        // A constructed generic names its definition.
        if (!(symbol.Arity > 0))
        {
            return;
        }

        Assert
            .Equal(
                expected,
                MemberOrderKey
                    .Of(
                        symbol
                            .Construct(
                                Enumerable
                                    .Repeat(
                                        compilation
                                            .GetSpecialType(
                                                SpecialType.System_Int32),
                                        symbol.Arity)
                                    .ToArray<ITypeSymbol>())));
    }
}
