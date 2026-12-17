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

    [Fact]
    public void Keeps_Base_On_A_Virtual_Event_A_Subclass_Can_Override()
    {
        // `base.Changed +=` calls Source's add accessor; a bare `Changed +=` calls the
        // add of the most-derived override, Leaf's here.
        const string source
            = """
            using System;
            class Source
            {
                public string Log = "";
                public virtual event Action Changed { add { Log += "source"; } remove { } }
            }
            class Middle : Source
            {
                public void Subscribe() { base.Changed += () => { }; }
            }
            sealed class Leaf : Middle
            {
                public override event Action Changed { add { Log += "leaf"; } remove { } }
            }
            static class Probe
            {
                public static string Run()
                {
                    var leaf = new Leaf();
                    leaf.Subscribe();
                    return leaf.Log;
                }
            }
            """;

        AssertComputesTheSame(
            "source",
            source);
    }

    [Fact]
    public void Keeps_Base_On_A_Virtual_Method_A_Subclass_Can_Override()
    {
        // `base.Sound()` is a non-virtual call to Animal.Sound; a bare `Sound()`
        // dispatches virtually, so in a Puppy it calls Puppy's override. Both bind to
        // Animal.Sound in Dog, so the speculative bind alone cannot tell them apart.
        const string source
            = """
            class Animal { public virtual string Sound() => "generic"; }
            class Dog : Animal { public string Describe() => "says " + base.Sound(); }
            sealed class Puppy : Dog { public override string Sound() => "yip"; }
            static class Probe
            {
                public static string Run() => new Puppy().Describe();
            }
            """;

        AssertComputesTheSame(
            "says generic",
            source);

        Assert
            .Contains(
                "base.Sound()",
                Rewrite(
                    source));
    }

    [Fact]
    public void Keeps_Base_On_A_Virtual_Property_A_Subclass_Can_Override()
    {
        const string source
            = """
            class Animal { public virtual string Name => "animal"; }
            class Dog : Animal { public string Describe() => "I am " + base.Name; }
            sealed class Puppy : Dog { public override string Name => "puppy"; }
            static class Probe
            {
                public static string Run() => new Puppy().Describe();
            }
            """;

        AssertComputesTheSame(
            "I am animal",
            source);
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
    public void Keeps_Base_On_An_Override_That_Is_Not_Sealed()
    {
        // `base.Sound()` in Hound binds to Dog's override, which Puppy overrides again.
        const string source
            = """
            class Animal { public virtual string Sound() => "generic"; }
            class Dog : Animal { public override string Sound() => "woof"; }
            class Hound : Dog { public string Describe() => base.Sound(); }
            sealed class Puppy : Hound { public override string Sound() => "yip"; }
            static class Probe
            {
                public static string Run() => new Puppy().Describe();
            }
            """;

        AssertComputesTheSame(
            "woof",
            source);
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
    public void Removes_Base_On_A_Sealed_Override()
    {
        // Dog seals its override, so nothing below Hound can change what `Sound()` calls.
        const string source
            = """
            class Animal { public virtual string Sound() => "generic"; }
            class Dog : Animal { public sealed override string Sound() => "woof"; }
            class Hound : Dog { public string Describe() => base.Sound(); }
            static class Probe
            {
                public static string Run() => new Hound().Describe();
            }
            """;

        AssertComputesTheSame(
            "woof",
            source);

        Assert
            .Contains(
                "=> Sound();",
                Rewrite(
                    source));
    }

    [Fact]
    public void Removes_Base_On_A_Virtual_Method_Called_In_A_Sealed_Class()
    {
        // A sealed Dog has no subclass to override Sound, and Dog itself does not.
        const string source
            = """
            class Animal { public virtual string Sound() => "generic"; }
            sealed class Dog : Animal { public string Describe() => base.Sound(); }
            static class Probe
            {
                public static string Run() => new Dog().Describe();
            }
            """;

        AssertComputesTheSame(
            "generic",
            source);

        Assert
            .Contains(
                "=> Sound();",
                Rewrite(
                    source));
    }

    [Fact]
    public void Removes_Base_On_A_Virtual_Method_Called_In_A_Struct()
    {
        // A struct cannot be derived from, and Point does not override ToString.
        const string source
            = """
            struct Point { public string Describe() => base.ToString(); }
            static class Probe
            {
                public static string Run() => new Point().Describe();
            }
            """;

        AssertComputesTheSame(
            "Point",
            source);

        Assert
            .Contains(
                "=> ToString();",
                Rewrite(
                    source));
    }

    // The probe computes `expected`, and so does the rewritten probe.
    private static void AssertComputesTheSame(
        string expected,
        string source)
    {
        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        Rewrite(
                            source)));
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
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
