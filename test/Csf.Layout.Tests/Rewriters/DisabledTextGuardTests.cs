using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Unit tests for <see cref="DisabledTextGuard"/> — the guard that keeps a symbol edit from
/// breaking a preprocessor configuration csf does not compile. csf parses ONE configuration, so
/// a reference inside an inactive <c>#if</c>/<c>#elif</c>/<c>#else</c> branch is disabled-text
/// trivia the syntax walk never sees; a name that appears as a whole word in that text is a
/// possible hidden reference and the edit is declined.
/// </summary>
public sealed class DisabledTextGuardTests
{
    [Fact]
    public void A_Name_Holding_A_Non_Identifier_Character_Is_Scanned_As_A_Whole_Word()
    {
        // `Hidden.Value` is not one identifier, so it takes the text scan rather than the word
        // set; it is found when it stands alone and not when an identifier character touches it.
        var alone
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if FOO
                        var v = Hidden.Value;
                #endif
                    }
                }
                """);

        var touched
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if FOO
                        var v = MyHidden.Value;
                #endif
                    }
                }
                """);

        Assert
            .True(
                alone
                    .MightReference(
                        "Hidden.Value"));

        Assert
            .False(
                touched
                    .MightReference(
                        "Hidden.Value"));
    }

    [Fact]
    public void A_Name_In_A_Branch_The_Defined_Symbols_Activate_Is_Not_In_Disabled_Text()
    {
        // With FOO defined the #if branch is active code and the #else branch is the disabled one.
        var guard
            = DisabledTextGuard
                .ForNode(
                    CSharpSyntaxTree
                        .ParseText(
                            """
                            class C
                            {
                                void M()
                                {
                            #if FOO
                                    WhenFoo();
                            #else
                                    Otherwise();
                            #endif
                                }
                            }
                            """,
                            new CSharpParseOptions()
                                .WithPreprocessorSymbols(
                                    "FOO"))
                        .GetRoot());

        Assert
            .False(
                guard
                    .MightReference(
                        "WhenFoo"));

        Assert
            .True(
                guard
                    .MightReference(
                        "Otherwise"));
    }

    [Fact]
    public void A_Name_Inside_An_Inactive_Elif_Branch_Might_Be_Referenced()
    {
        var guard
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if true
                        Visible();
                #elif BAR
                        Hidden();
                #endif
                    }
                }
                """);

        Assert
            .True(
                guard
                    .MightReference(
                        "Hidden"));
    }

    [Fact]
    public void A_Name_Inside_An_Inactive_Else_Branch_Might_Be_Referenced()
    {
        var guard
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if true
                        Visible();
                #else
                        Hidden();
                #endif
                    }
                }
                """);

        Assert
            .True(
                guard
                    .MightReference(
                        "Hidden"));
    }

    [Fact]
    public void A_Name_Inside_An_Inactive_If_Branch_Might_Be_Referenced()
    {
        var guard
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if FOO
                        Hidden();
                #endif
                    }
                }
                """);

        Assert
            .True(
                guard
                    .MightReference(
                        "Hidden"));
    }

    [Fact]
    public void A_Name_Is_Matched_As_A_Whole_Word()
    {
        // `HiddenHelper` and `_Hidden` contain `Hidden` as text but are other identifiers; only a
        // whole-word occurrence is a possible reference.
        var guard
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if FOO
                        HiddenHelper();
                        _Hidden = 1;
                        Hidden2();
                #endif
                    }
                }
                """);

        Assert
            .False(
                guard
                    .MightReference(
                        "Hidden"));

        Assert
            .True(
                guard
                    .MightReference(
                        "HiddenHelper"));

        Assert
            .True(
                guard
                    .MightReference(
                        "Hidden2"));
    }

    [Fact]
    public void A_Name_Is_Matched_Case_Sensitively()
    {
        var guard
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if FOO
                        Hidden();
                #endif
                    }
                }
                """);

        Assert
            .False(
                guard
                    .MightReference(
                        "hidden"));
    }

    [Fact]
    public void A_Name_Only_In_Active_Code_Is_Not_Referenced_By_Disabled_Text()
    {
        // The guard answers for disabled text only: a visible reference is the syntax walk's job.
        var guard
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                        Visible();
                #if FOO
                        Hidden();
                #endif
                    }
                }
                """);

        Assert
            .False(
                guard
                    .MightReference(
                        "Visible"));
    }

    [Fact]
    public void A_Root_With_Directives_But_No_Disabled_Text_Gives_The_None_Guard()
    {
        // A region and an always-taken #if hold no inactive branch.
        var guard
            = GuardFor(
                """
                #region R
                class C
                {
                #if true
                    void M() { }
                #endif
                }
                #endregion
                """);

        Assert
            .Same(
                DisabledTextGuard.None,
                guard);
    }

    [Fact]
    public void A_Root_Without_Disabled_Text_Gives_The_None_Guard()
    {
        var guard
            = GuardFor(
                "class C { void M() { Visible(); } }");

        Assert
            .Same(
                DisabledTextGuard.None,
                guard);
    }

    [Fact]
    public void Disabled_Text_Holding_An_Identifier_Contains_An_Identifier()
    {
        var guard
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if FOO
                        _x = 1;
                #endif
                    }
                }
                """);

        Assert
            .True(
                guard
                    .ContainsAnyIdentifier());
    }

    [Fact]
    public void Disabled_Text_Holding_Only_Numbers_And_Punctuation_Contains_No_Identifier()
    {
        var guard
            = GuardFor(
                """
                class C
                {
                    void M()
                    {
                #if FOO
                        123 + 456;
                #endif
                    }
                }
                """);

        Assert
            .NotSame(
                DisabledTextGuard.None,
                guard);

        Assert
            .False(
                guard
                    .ContainsAnyIdentifier());
    }

    private static DisabledTextGuard GuardFor(
        string source)
        => DisabledTextGuard
            .ForNode(
                Parse(
                    source)
                    .GetRoot());

    [Fact]
    public void For_Trees_Sees_The_Disabled_Text_Of_Every_Tree()
    {
        // A private member of a partial type can be named in an inactive branch of ANOTHER file.
        var guard
            = DisabledTextGuard
                .ForTrees(
                    [
                        Parse(
                            "partial class C { void Hidden() { } }"),
                        Parse(
                            """
                            partial class C
                            {
                                void M()
                                {
                            #if FOO
                                    Hidden();
                            #endif
                                }
                            }
                            """)
                    ]);

        Assert
            .True(
                guard
                    .MightReference(
                        "Hidden"));
    }

    [Fact]
    public void For_Trees_Without_Disabled_Text_Gives_The_None_Guard()
    {
        var guard
            = DisabledTextGuard
                .ForTrees(
                    [
                        Parse(
                            "class A { }"),
                        Parse(
                            "class B { }")
                    ]);

        Assert
            .Same(
                DisabledTextGuard.None,
                guard);
    }

    private static SyntaxTree Parse(
        string source)
        => CSharpSyntaxTree
            .ParseText(
                source);

    [Fact]
    public void The_None_Guard_References_Nothing()
    {
        Assert
            .False(
                DisabledTextGuard
                    .None
                    .MightReference(
                        "Hidden"));

        Assert
            .False(
                DisabledTextGuard
                    .None
                    .MightReference(
                        "Hidden.Value"));

        Assert
            .False(
                DisabledTextGuard
                    .None
                    .ContainsAnyIdentifier());
    }
}
