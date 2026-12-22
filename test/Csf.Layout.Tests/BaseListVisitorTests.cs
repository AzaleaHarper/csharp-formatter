using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Spec § 6: an inheritance list always chops, <c>:</c> on its own line at +4 and each
/// continuation item at the same +4.
/// </summary>
public class BaseListVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData(
        "public class C : IA, // note\n    IB { }",
        "public class C\n    : IA, // note\n    IB { }\n")]
    [InlineData(
        "public class C : IA,\n    // note\n    IB { }",
        "public class C\n    : IA,\n    // note\n    IB { }\n")]
    [InlineData(
        "public class C : IA, IB // note\n{ }",
        "public class C\n    : IA,\n    IB // note\n{\n}\n")]
    [InlineData(
        "public class C\n    // note\n    : IA { }",
        "public class C\n    // note\n    : IA { }\n")]
    [InlineData(
        "public class G<T, U>\n    where T : class // note\n    where U : struct { }",
        "public class G<T, U>\n    where T : class // note\n    where U : struct { }\n")]
    [InlineData(
        "public class G<T, U>\n    where T : class\n    // note\n    where U : struct { }",
        "public class G<T, U>\n    where T : class\n    // note\n    where U : struct { }\n")]
    [InlineData(
        "public class G<T>\n    where T : class // note\n{ }",
        "public class G<T>\n    where T : class // note\n{\n}\n")]
    public void Comment_In_Base_List_Or_Constraints_Stays_In_Place(
        string source,
        string expected)
        => Assert.Equal(
            expected,
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(source)));

    [Fact]
    public void Empty_Or_Missing_Renders_Nothing()
    {
        Assert.Equal(
            "",
            _renderer
                .Render(
                    BaseListVisitor.Build(null)));
    }

    [Fact]
    public void Generic_Base_With_Multiple_Args_Preserves_Inline()
    {
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                """class C : Dictionary<string, int> { }""")!;

        Assert.Equal(
            "\n    : Dictionary<string, int>",
            _renderer
                .Render(
                    BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }

    [Fact]
    public void Multi_Base_Continuations_Indent_At_Flat_Plus_Four()
    {
        // Each continuation base aligns with the `:` — multiple inheritance needs no extra level.
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                """class C : IResult, IEquatable<C> { }""")!;

        Assert.Equal(
            "\n    : IResult,\n    IEquatable<C>",
            _renderer
                .Render(
                    BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }

    [Fact]
    public void Primary_Constructor_Base_Call_Chops_Two_Arguments()
    {
        // Two arguments chop as every argument list does: each sits a further +4 from the base
        // line.
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                """class C(int a, int b) : B(a, b) { }""")!;

        Assert.Equal(
            "\n    : B(\n        a,\n        b)",
            _renderer
                .Render(
                    BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }

    [Fact]
    public void Primary_Constructor_Base_Call_Keeps_One_Atom_Argument_Inline()
    {
        // A base-type call's one atom argument stays beside its `(`, as a call's does (spec
        // § 3, exception 9).
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                """class C(int a) : B(a) { }""")!;

        Assert.Equal(
            "\n    : B(a)",
            _renderer
                .Render(
                    BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }

    [Fact]
    public void Single_Base_Type_Chops_To_Own_Line()
    {
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                """class C : IDisposable { }""")!;

        Assert.Equal(
            "\n    : IDisposable",
            _renderer
                .Render(
                    BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }

    [Fact]
    public void Three_Bases_All_Continuations_Aligned()
    {
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                """class C : A, B, C { }""")!;

        Assert.Equal(
            "\n    : A,\n    B,\n    C",
            _renderer
                .Render(
                    BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }
}
