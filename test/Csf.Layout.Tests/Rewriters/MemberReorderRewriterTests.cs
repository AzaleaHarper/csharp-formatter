using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class MemberReorderRewriterTests
{
    [Fact]
    public void Alphabetizes_Within_Group()
    {
        var source
            = """class C { public int Zed { get; } public int Alpha { get; } }""";

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "Alpha",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """Zed""",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void Groups_All_Static_Fields_Together_Not_Just_Static_Readonly()
    {
        // A plain (non-readonly) static field belongs to the static-field group,
        // ahead of every instance field.
        var source
            = """
            class C
            {
                private int _instance;
                private static int _mutableStatic;
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "_mutableStatic",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """_instance""",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void Groups_By_Kind()
    {
        var source
            = """
            class C
            {
                public void F() { }
                public int X { get; set; }
                private int _f;
                public C() { }
                private const int A = 1;
            }
            """;

        var output
            = Rewrite(
                source);

        var idxConst
            = output
                .IndexOf(
                    "const int A",
                    StringComparison.Ordinal);

        var idxField
            = output
                .IndexOf(
                    "int _f",
                    StringComparison.Ordinal);

        var idxCtor
            = output
                .IndexOf(
                    "public C()",
                    StringComparison.Ordinal);

        var idxProp
            = output
                .IndexOf(
                    "int X",
                    StringComparison.Ordinal);

        var idxMethod
            = output
                .IndexOf(
                    "void F()",
                    StringComparison.Ordinal);

        Assert
            .True(
                idxConst < idxField);

        Assert
            .True(
                idxField < idxCtor);

        Assert
            .True(
                idxCtor < idxProp);

        Assert
            .True(
                idxProp < idxMethod);
    }

    [Fact]
    public void Groups_In_Newspaper_Kind_Order()
    {
        // const < static field < instance field < ctor < property/indexer <
        // event < method < nested type.
        var source
            = """
            class C
            {
                class Nested { }
                public void M() { }
                public event System.Action E;
                public int P { get; set; }
                public C() { }
                private int _instance;
                private static int _static;
                private const int K = 1;
            }
            """;

        var output
            = Rewrite(
                source);

        var idxConst
            = output
                .IndexOf(
                    "const int K",
                    StringComparison.Ordinal);

        var idxStatic
            = output
                .IndexOf(
                    "_static",
                    StringComparison.Ordinal);

        var idxInstance
            = output
                .IndexOf(
                    "_instance",
                    StringComparison.Ordinal);

        var idxCtor
            = output
                .IndexOf(
                    "public C()",
                    StringComparison.Ordinal);

        var idxProp
            = output
                .IndexOf(
                    "int P",
                    StringComparison.Ordinal);

        var idxEvent
            = output
                .IndexOf(
                    "event System.Action E",
                    StringComparison.Ordinal);

        var idxMethod
            = output
                .IndexOf(
                    "void M()",
                    StringComparison.Ordinal);

        var idxNested
            = output
                .IndexOf(
                    "class Nested",
                    StringComparison.Ordinal);

        Assert
            .True(
                idxConst < idxStatic,
                "const before static field");

        Assert
            .True(
                idxStatic < idxInstance,
                """static field before instance field""");

        Assert
            .True(
                idxInstance < idxCtor,
                "instance field before ctor");

        Assert
            .True(
                idxCtor < idxProp,
                "ctor before property");

        Assert
            .True(
                idxProp < idxEvent,
                "property before event");

        Assert
            .True(
                idxEvent < idxMethod,
                "event before method");

        Assert
            .True(
                idxMethod < idxNested,
                "method before nested type");
    }

    [Fact]
    public void Keeps_A_Static_Initializer_That_Runs_Code_After_The_Ones_Written_Before_It()
    {
        // PathJoin.Of may read Paths.Root: sorted, Logs would run first and see Root unset.
        var source
            = """
              class Paths
              {
                  public static readonly string Root = "/srv";
                  public static readonly string Logs = PathJoin.Of("logs");
              }
              """;

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Theory]
    [InlineData("new()")]
    [InlineData("new List<int>()")]
    [InlineData("Other.Make()")]
    [InlineData("Other.Value")]
    [InlineData("$\"{Other.Value}\"")]
    [InlineData("[]")]
    [InlineData("new[] { Other.Make() }")]
    [InlineData("new object[] { Other.Make() }")]
    [InlineData("new object[Other.Count]")]
    [InlineData("(Other)1")]
    public void Keeps_Initializers_That_May_Run_Code_In_The_Order_Written(
        string initializer)
    {
        var source
            = $"class C {{ object _b = {initializer}; object _a = {initializer}; }}";

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    // A user-defined operator or conversion runs code: on a `default` of another type, or one
    // the member's type declares, from a number or from `null` (to a struct).
    [Theory]
    [InlineData(
        "int",
        "(int)default(Meter)")]
    [InlineData(
        "int",
        "-default(Meter)")]
    [InlineData(
        "int[]",
        "new int[] { default(Meter) }")]
    [InlineData(
        "Zone",
        "26")]
    [InlineData(
        "Zone",
        "null")]
    [InlineData(
        "Zone",
        "(null)!")]
    [InlineData(
        "object",
        "new Zone[] { 26 }")]
    [InlineData(
        "Zone?",
        "26")]
    public void Keeps_Initializers_Whose_Operator_Or_Conversion_May_Run_Code_In_The_Order_Written(
        string type,
        string initializer)
    {
        var source
            = $"class C {{ {type} _b = {initializer}; {type} _a = {initializer}; }}";

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Keeps_Instance_Initializers_That_Run_Code_In_The_Order_Written()
    {
        var source
            = """
              class Ticket
              {
                  public readonly int Second = Sequence.Next();
                  public readonly int First = Sequence.Next();
              }
              """;

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Theory]
    [InlineData("struct S { public int Z; public int A; public void M() { } }")]
    [InlineData("record struct S { public int Z; public int A; }")]
    [InlineData("struct S { public int Z { get; set; } public int A; }")]
    [InlineData("struct S { public event System.Action Z; public int A; }")]
    [InlineData("[StructLayout(LayoutKind.Sequential)] class S { public int Z; public int A; }")]
    [InlineData("[StructLayout(LayoutKind.Sequential, Pack = 1)] struct S { public int Z; public int A; }")]
    [InlineData("[System.Runtime.InteropServices. StructLayout(LayoutKind.Sequential)] class S { public int Z; public int A; }")]
    [InlineData("[global::System.Runtime.InteropServices.StructLayoutAttribute(LayoutKind.Sequential)] class S { public int Z; public int A; }")]
    [InlineData("struct S { public int B; public string A => field ??= \"a\"; public int C; }")]
    public void Leaves_A_Sequential_Type_As_Written_When_Its_Fields_Would_Move(
        string source)
    {
        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_A_Type_As_Written_When_Its_Initialization_Order_Crosses_Groups()
    {
        // The property's initializer runs first; kept first, it would sit among the fields.
        var source
            = """
              class C
              {
                  public static int P { get; } = Other.Make();
                  public static readonly int F = Other.Make();
                  public void Q() { }
                  public void A() { }
              }
              """;

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_A_Type_As_Written_When_Its_Instance_Initialization_Order_Crosses_Groups()
    {
        // Each constructor runs the property's initializer first; kept first, it would sit
        // among the fields.
        var source
            = """
              class C
              {
                  public int P { get; } = Other.Make();
                  private readonly int _f = Other.Make();
                  public void Q() { }
                  public void A() { }
              }
              """;

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Orders_Ctors_By_Arity()
    {
        var source
            = """
            class C
            {
                public C(int a, int b) { }
                public C() { }
                public C(int a) { }
            }
            """;

        var output
            = Rewrite(
                source);

        var idx0
            = output
                .IndexOf(
                    "public C()",
                    StringComparison.Ordinal);

        var idx1
            = output
                .IndexOf(
                    "public C(int a)",
                    StringComparison.Ordinal);

        var idx2
            = output
                .IndexOf(
                    "public C(int a, int b)",
                    StringComparison.Ordinal);

        Assert
            .True(
                idx0 < idx1 && idx1 < idx2);
    }

    [Fact]
    public void Reorders_Extension_Block_Members_Within_Their_Own_Block()
    {
        var source
            = """
            static class E
            {
                extension(string text)
                {
                    public int Zed() => 1;
                    public int Alpha => 2;
                }

                extension(int number)
                {
                    public int Yak() => 3;
                    public int Beta => 4;
                }

                public static int First() => 0;
            }
            """;

        const string expected
            = """
            static class E
            {

                public static int First() => 0;
                extension(string text)
                {
                    public int Alpha => 2;
                    public int Zed() => 1;
                }

                extension(int number)
                {
                    public int Beta => 4;
                    public int Yak() => 3;
                }
            }
            """;

        Assert
            .Equal(
                expected,
                Rewrite(
                    source));
    }

    [Fact]
    public void Reorders_Union_Members_But_Not_Its_Case_Types()
    {
        var source
            = """union Pet(Dog, Cat) { public string Zed() => ""; public bool Alpha => true; }""";

        Assert
            .Equal(
                """union Pet(Dog, Cat) { public bool Alpha => true; public string Zed() => ""; }""",
                Rewrite(
                    source));
    }

    [Fact]
    public void Skips_Type_With_Cross_Referencing_Initializer()
    {
        // _b's initializer references sibling _a; reordering would change which
        // field initialiser runs first, so the whole type is left alone.
        var source
            = "class C { private int _b = _a; private int _a = 1; }";

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "_b",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            "_a",
                            StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(
        "[StructLayout(LayoutKind.Auto)] struct S { public int Z; public int A; }",
        "[StructLayout(LayoutKind.Auto)] struct S { public int A; public int Z; }")]
    [InlineData(
        "[StructLayout(LayoutKind.Explicit)] struct S { [FieldOffset(4)] public int Z; [FieldOffset(0)] public int A; }",
        "[StructLayout(LayoutKind.Explicit)] struct S { [FieldOffset(0)] public int A; [FieldOffset(4)] public int Z; }")]
    [InlineData(
        "struct S { public int A; public int Z; public void Q() { } public void B() { } }",
        "struct S { public int A; public int Z; public void B() { } public void Q() { } }")]
    [InlineData(
        "struct S { public int Z => 1; public int A => 2; }",
        "struct S { public int A => 2; public int Z => 1; }")]
    [InlineData(
        "class S { public int Z; public int A; }",
        "class S { public int A; public int Z; }")]
    public void Sorts_A_Type_Whose_Layout_Is_Not_Its_Field_Order(
        string source,
        string expected)
    {
        Assert
            .Equal(
                expected,
                Rewrite(
                    source));
    }

    [Fact]
    public void Sorts_Initializers_Between_Two_That_Run_Code_Among_Themselves()
    {
        var output
            = Rewrite(
                """
                class C
                {
                    static readonly Clock Z = Clock.Start();
                    static readonly int C3 = 3;
                    static readonly int B2 = 2;
                    static readonly Clock Y = Clock.Start();
                    public void Q() { }
                    public void A() { }
                }
                """);

        Assert
            .Equal(
                """
                class C
                {
                    static readonly Clock Z = Clock.Start();
                    static readonly int B2 = 2;
                    static readonly int C3 = 3;
                    static readonly Clock Y = Clock.Start();
                    public void A() { }
                    public void Q() { }
                }
                """,
                output);
    }

    [Theory]
    [InlineData(
        "1",
        "2")]
    [InlineData(
        "\"b\"",
        "string.Empty")]
    [InlineData(
        "null!",
        "default!")]
    [InlineData(
        "nameof(B)",
        "typeof(int)")]
    [InlineData(
        "() => Other.Run()",
        "delegate { }")]
    [InlineData(
        "-1",
        "(byte)(1 << 2)")]
    [InlineData(
        "new[] { 1, 2 }",
        "new int[3]")]
    [InlineData(
        "int.MaxValue",
        "true ? 1 : 2")]
    public void Sorts_Initializers_That_Run_No_Code(
        string first,
        string second)
    {
        var output
            = Rewrite(
                $"class C {{ object _b = {first}; object _a = {second}; }}");

        Assert
            .Equal(
                $"class C {{ object _a = {second}; object _b = {first}; }}",
                output);
    }

    [Theory]
    [InlineData(
        "int",
        "default(int)")]
    [InlineData(
        "int",
        "(int)1.5 + -2")]
    [InlineData(
        "Zone",
        "default")]
    [InlineData(
        "Zone",
        "default!")]
    [InlineData(
        "Zone?",
        "null")]
    [InlineData(
        "Zone[]",
        "null")]
    [InlineData(
        "int?[]",
        "new int?[] { null, 1 }")]
    [InlineData(
        "System.Func<int>",
        "() => 1")]
    [InlineData(
        "string",
        "nameof(Zone)")]
    [InlineData(
        "object",
        "typeof(Zone)")]
    [InlineData(
        "object",
        "new Zone[2]")]
    public void Sorts_Initializers_That_Run_No_Code_Whatever_The_Member_Type(
        string type,
        string initializer)
    {
        Assert
            .Equal(
                $"class C {{ {type} _a = {initializer}; {type} _b = {initializer}; }}",
                Rewrite(
                    $"class C {{ {type} _b = {initializer}; {type} _a = {initializer}; }}"));
    }

    // The syntax alone cannot see that `null!` into a class or `typeof(...)` into `Type` runs
    // no code. The semantic phase marks a member it proves runs none (InitializerProof), and
    // a marked member sorts among the members that run none; an unmarked one keeps its place.
    [Fact]
    public void Sorts_Members_Marked_As_Proven_To_Run_No_Code()
    {
        const string source
            = "class C { int _gate = Gate.Open(); Type _beta = typeof(C); List<int> _alpha = null!; }";

        Assert
            .Equal(
                source,
                Rewrite(
                    source));

        Assert
            .Equal(
                "class C { int _gate = Gate.Open(); List<int> _alpha = null!; Type _beta = typeof(C); }",
                RewriteMarking(
                    source,
                    "_alpha",
                    "_beta"));

        // _beta still counts as code, so _alpha keeps its place after it.
        Assert
            .Equal(
                source,
                RewriteMarking(
                    source,
                    "_alpha"));
    }

    private static string Rewrite(
        string source)
        => new MemberReorderRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();

    private static string RewriteMarking(
        string source,
        params string[] names)
    {
        var root
            = CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        var marked
            = root
                .ReplaceNodes(
                    root
                        .DescendantNodes()
                        .OfType<FieldDeclarationSyntax>()
                        .Where(
                            field =>
                                names
                                    .Contains(
                                        field
                                            .Declaration
                                            .Variables[0]
                                            .Identifier
                                            .ValueText)),
                    (_, field) =>
                        field
                            .WithAdditionalAnnotations(
                                MemberReorderRewriter.ProvenToRunNoCode));

        return new MemberReorderRewriter()
            .Visit(
                marked)
            .ToFullString();
    }
}
