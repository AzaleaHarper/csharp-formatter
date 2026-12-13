using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RedundantBaseQualifierRewriterTests
{
    [Fact]
    public void Keeps_Base_On_A_New_Hidden_Member()
    {
        // Derived `new`-hides Value, so the bare `Value` binds to the derived field, not
        // Base.Value. Dropping base. would read a DIFFERENT member — keep the qualifier.
        var output
            = Rewrite(
                "class Base { public int Value = 1; }"
                    + " class Derived : Base { public new int Value = 2;"
                    + " public int Read() { return base.Value; } }");

        Assert
            .Contains(
                "base.Value",
                output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new RedundantBaseQualifierRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Keeps_Base_On_An_Overridden_Method()
    {
        // Derived overrides M, so the bare `M` binds to the override (most-derived), not
        // Base.M. base.M() reaches PAST the override; dropping base. changes the target.
        var output
            = Rewrite(
                "class Base { public virtual void M() { } }"
                    + " class Derived : Base { public override void M() { }"
                    + " public void Call() { base.M(); } }");

        Assert
            .Contains(
                "base.M()",
                output);
    }

    [Fact]
    public void Keeps_Base_On_Recursion_Trap_Inside_An_Override()
    {
        // The classic trap: inside the override of M, base.M() forwards to the base
        // implementation, but the bare `M` binds to THIS override — dropping base. makes
        // M() call itself (infinite recursion). Must keep the qualifier.
        var output
            = Rewrite(
                "class Base { public virtual void M() { } }"
                    + " class Derived : Base { public "
                    + "override void M() { base.M(); } }");

        Assert
            .Contains(
                "base.M()",
                output);
    }

    [Fact]
    public void Removes_Base_On_A_Non_Virtual_Property_Not_Hidden()
    {
        // Base.Prop is a plain non-virtual property the derived neither overrides nor
        // hides, so bare `Prop` binds to the same member — base. is pure noise.
        var output
            = Rewrite(
                "class Base { public int Prop { get { return 1; } } }"
                    + " class Derived : Base { public "
                    + "int Read() { return base.Prop; } }");

        Assert
            .Contains(
                "return Prop;",
                output);

        Assert
            .DoesNotContain(
                "base.Prop",
                output);
    }

    [Fact]
    public void Removes_Base_When_Member_Only_In_Base()
    {
        // M exists only on Base and is not overridden or hidden, so the bare `M` binds to
        // exactly Base.M — base. adds nothing.
        var output
            = Rewrite(
                "class Base { public void M() { } }"
                    + " class Derived : Base { public "
                    + "void Call() { base.M(); } }");

        Assert
            .Contains(
                "M();",
                output);

        Assert
            .DoesNotContain(
                "base.M()",
                output);
    }
}
