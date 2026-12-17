using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Code in an <c>#if</c> branch that no compilation compiles is reordered like live code (#308,
/// her ruling 2026-12-14): csf binds it in a variant compilation with the branch's symbols
/// defined and rewrites its calls. Until then a name in such code dropped every family it could
/// reach, wherever that family was declared.
/// </summary>
public sealed class InactiveCodeReorderTests
{
    private const string Calc
        = """
        static class Calc
        {
            public static int Sub(int minuend, int amount) => minuend - amount;
        }
        """;

    [Fact]
    public void A_File_Wrapped_Whole_In_An_Inactive_Branch_Is_Rewritten()
    {
        // The #308 shape: a test file wrapped in #if EXTRAS calls a helper of live code.
        var output
            = Reordered(
                Calc,
                """
                #if EXTRAS
                class QaUse
                {
                    int Run() => Calc.Sub(10, 3);
                }
                #endif
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);

        Assert
            .Contains(
                "Calc.Sub(3, 10)",
                output[1]);
    }

    [Fact]
    public void A_Live_Call_Beside_An_Inactive_Branch_Is_Rewritten_Once()
    {
        // The variant compiles the live call too: its edit there must be the live one.
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                #if FOO
                    int Other() => Calc.Sub(20, 7);
                #endif
                    int Run() => Calc.Sub(10, 3);
                }
                """);

        Assert
            .Equal(
                """
                class Use
                {
                #if FOO
                    int Other() => Calc.Sub(7, 20);
                #endif
                    int Run() => Calc.Sub(3, 10);
                }
                """,
                output[1]);
    }

    [Fact]
    public void A_Call_Of_The_Same_Name_That_Binds_To_Nothing_Keeps_The_Reorder()
    {
        List<InactiveCodeWarning> warnings
            = new();

        var output
            = Reordered(
                warnings,
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                #if FOO
                    int Other() => Missing.Sub(10, 3);
                #endif
                }
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);

        Assert
            .Contains(
                "Missing.Sub(10, 3)",
                output[1]);

        var warning
            = Assert
                .Single(
                    warnings);

        Assert
            .Equal(
                (
                    "second.cs",
                    5),
                (
                    warning
                        .Path,
                    warning
                        .Line));
    }

    [Fact]
    public void A_Call_To_Another_Method_Of_The_Same_Name_Keeps_The_Reorder()
    {
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                #if FOO
                    int Other() => Tally.Sub(10, 3);
                #endif
                }

                static class Tally
                {
                    public static int Sub(int count, int total) => total;
                }
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);

        Assert
            .Contains(
                "Tally.Sub(10, 3)",
                output[1]);
    }

    [Fact]
    public void A_Method_Declared_Only_In_An_Inactive_Branch_Keeps_Its_Order()
    {
        // Its callers may sit in other projects' inactive code, which one project's variant
        // cannot bind: not reordered yet.
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                #if FOO
                    static int Div(int numerator, int denominator) => numerator / denominator;
                    int Run() => Div(10, 2);
                #endif
                }
                """);

        Assert
            .Contains(
                "Div(int numerator, int denominator)",
                output[1]);

        Assert
            .Contains(
                "Div(10, 2)",
                output[1]);
    }

    [Fact]
    public void An_Override_In_An_Inactive_Branch_Is_Reordered_With_Its_Base()
    {
        var output
            = Reordered(
                """
                class Shape
                {
                    public virtual int Area(int width, int depth) => width * depth;
                }
                """,
                """
                class Square : Shape
                {
                #if FOO
                    public override int Area(int width, int depth) => width * width;
                #endif
                }
                """);

        Assert
            .Contains(
                "Area(int depth, int width) => width * depth",
                output[0]);

        Assert
            .Contains(
                "Area(int depth, int width) => width * width",
                output[1]);
    }

    [Fact]
    public void A_Using_In_An_Inactive_Branch_That_Takes_Over_A_Live_Call_Keeps_The_Order()
    {
        // With FOO defined, 0.Sub(10, 3) binds to Tools' Sub (exact int arguments), whose
        // parameters are already in order: rewriting the call for Lib's new order would pass
        // Tools' Sub its arguments swapped.
        var output
            = Reordered(
                """
                namespace Lib
                {
                    public static class CalcExtensions
                    {
                        public static int Sub(this int start, long minuend, long amount) => (int)(minuend - amount);
                    }
                }

                namespace Tools
                {
                    public static class ToolExtensions
                    {
                        public static int Sub(this int start, int count, int total) => total;
                    }
                }
                """,
                """
                #if FOO
                using Tools;
                #endif
                using Lib;

                class Use
                {
                    int Run() => 0.Sub(10, 3);
                }
                """);

        Assert
            .Contains(
                "Sub(this int start, long minuend, long amount)",
                output[0]);

        Assert
            .Contains(
                "0.Sub(10, 3)",
                output[1]);
    }

    [Fact]
    public void Code_No_Symbol_Set_Turns_On_Keeps_The_Reorder()
    {
        List<InactiveCodeWarning> warnings
            = new();

        var output
            = Reordered(
                warnings,
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                #if false
                    int Other() => Calc.Sub(10, 3);
                #endif
                }
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);

        Assert
            .Contains(
                "Other() => Calc.Sub(10, 3)",
                output[1]);

        var warning
            = Assert
                .Single(
                    warnings);

        Assert
            .Equal(
                (
                    "second.cs",
                    5),
                (
                    warning
                        .Path,
                    warning
                        .Line));
    }

    [Fact]
    public void An_Overload_That_Takes_Over_One_Of_Two_Neighbouring_Calls_Keeps_The_Order()
    {
        // With FOO defined only the first call binds to the int overload: the edits of the two
        // compilations differ in one of two calls that sit side by side.
        var output
            = Reordered(
                """
                static class Calc
                {
                    public static long Sub(long minuend, long amount) => minuend - amount;
                #if FOO
                    public static int Sub(int count, int total) => total;
                #endif
                }
                """,
                """
                class Use
                {
                    static long Add(long left, long right) => left + right;

                    long Run() => Add(Calc.Sub(10, 3), Calc.Sub(20L, 7L));
                }
                """);

        Assert
            .Contains(
                "Sub(long minuend, long amount)",
                output[0]);

        Assert
            .Contains(
                "Add(Calc.Sub(10, 3), Calc.Sub(20L, 7L))",
                output[1]);
    }

    [Fact]
    public void A_Method_An_Inactive_Branch_Keeps_In_Order_Leaves_Another_Reordered()
    {
        var output
            = Reordered(
                """
                static class Calc
                {
                    public static long Sub(long minuend, long amount) => minuend - amount;
                #if FOO
                    public static int Sub(int count, int total) => total;
                #endif
                    public static long Div(long numerator, long denominator) => numerator / denominator;
                }
                """,
                """
                class Use
                {
                    long Run() => Calc.Sub(10, 3) + Calc.Div(12, 4);
                }
                """);

        Assert
            .Contains(
                "Sub(long minuend, long amount)",
                output[0]);

        Assert
            .Contains(
                "Div(long denominator, long numerator)",
                output[0]);

        Assert
            .Contains(
                "Calc.Sub(10, 3) + Calc.Div(4, 12)",
                output[1]);
    }

    [Fact]
    public void An_Overload_In_An_Inactive_Branch_That_Takes_Over_A_Call_Elsewhere_Keeps_The_Order()
    {
        // With FOO defined, the call in the other file binds to the int overload, whose
        // parameters are already in order: rewriting it for the long overload's new order would
        // pass the int one its arguments swapped.
        var output
            = Reordered(
                """
                static class Calc
                {
                    public static long Sub(long minuend, long amount) => minuend - amount;
                #if FOO
                    public static int Sub(int count, int total) => total;
                #endif
                }
                """,
                """
                class Use
                {
                    long Run() => Calc.Sub(10, 3);
                }
                """);

        Assert
            .Contains(
                "Sub(long minuend, long amount)",
                output[0]);

        Assert
            .Contains(
                "Calc.Sub(10, 3)",
                output[1]);
    }

    [Fact]
    public void A_Not_Debug_Branch_Under_A_Debug_Build_Is_Rewritten()
    {
        var rewrites
            = WholeSetParameterReorder
                .Run(
                    Model(
                        """
                        class Use
                        {
                        #if !DEBUG
                            int Run() => Calc.Sub(10, 3);
                        #endif
                        }
                        """,
                        "DEBUG"));

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                rewrites[CalcPath]);

        Assert
            .Contains(
                "Calc.Sub(3, 10)",
                rewrites[UsePath]);
    }

    [Fact]
    public void A_Call_An_Overload_Of_One_Target_Framework_Takes_Over_Keeps_The_Order()
    {
        // Built for net11.0 the call binds to the int overload, whose parameters are already in
        // order: rewriting it for the long overload's new order would pass the int one its
        // arguments swapped.
        var rewrites
            = WholeSetParameterReorder
                .Run(
                    TargetsModel(
                        """
                        static class Calc
                        {
                            public static long Sub(long minuend, long amount) => minuend - amount;
                        #if NET11_0_OR_GREATER
                            public static int Sub(int count, int total) => total;
                        #endif
                        }
                        """,
                        """
                        class Use
                        {
                            long Run() => Calc.Sub(10, 3);
                        }
                        """,
                        (
                            "net10.0",
                            []),
                        (
                            "net11.0",
                            [
                                "NET11_0_OR_GREATER"
                            ])));

        Assert
            .Empty(
                rewrites);
    }

    [Fact]
    public void A_Method_One_Target_Framework_Keeps_In_Order_Leaves_Another_Reordered()
    {
        var rewrites
            = WholeSetParameterReorder
                .Run(
                    TargetsModel(
                        """
                        static class Calc
                        {
                            public static long Sub(long minuend, long amount) => minuend - amount;
                        #if NET11_0_OR_GREATER
                            public static int Sub(int count, int total) => total;
                        #endif
                            public static long Div(long numerator, long denominator) => numerator / denominator;
                        }
                        """,
                        """
                        class Use
                        {
                            long Run() => Calc.Sub(10, 3) + Calc.Div(12, 4);
                        }
                        """,
                        (
                            "net10.0",
                            []),
                        (
                            "net11.0",
                            [
                                "NET11_0_OR_GREATER"
                            ])));

        Assert
            .Contains(
                "Sub(long minuend, long amount)",
                rewrites[CalcPath]);

        Assert
            .Contains(
                "Div(long denominator, long numerator)",
                rewrites[CalcPath]);

        Assert
            .Contains(
                "Calc.Sub(10, 3) + Calc.Div(4, 12)",
                rewrites[UsePath]);
    }

    [Fact]
    public void A_Static_Form_Extension_Call_An_Inactive_Overload_Takes_Over_Keeps_The_Order()
    {
        // Built with FOO the call binds to the static overload: Sub keeps its order, and Div,
        // which has nothing to do with it, is reordered.
        string[] before =
        [
            Extensions,
            ExtensionProbe
        ];

        var output
            = Reordered(
                Extensions,
                ExtensionProbe);

        AssertSameResults(
            output,
            before);

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "FOO"),
                Executed
                    .Run(
                        output,
                        "FOO"));

        Assert
            .Contains(
                "Calc.Div(4, 12)",
                output[1]);
    }

    [Fact]
    public void A_Static_Form_Extension_Call_An_Inactive_Overload_Takes_Over_Keeps_The_Order_In_A_Project()
    {
        var rewrites
            = WholeSetParameterReorder
                .Run(
                    TargetsModel(
                        Extensions,
                        ExtensionProbe,
                        (
                            "net10.0",
                            [])));

        string[] after =
        [
            rewrites
                .GetValueOrDefault(
                    CalcPath)
                ?? Extensions,
            rewrites[UsePath]
        ];

        Assert
            .Equal(
                Executed
                    .Run(
                        [
                            Extensions,
                            ExtensionProbe
                        ],
                        "FOO"),
                Executed
                    .Run(
                        after,
                        "FOO"));

        Assert
            .Contains(
                "Calc.Div(4, 12)",
                rewrites[UsePath]);
    }

    [Fact]
    public void A_Method_Group_A_Using_In_An_Inactive_Branch_Takes_Over_Keeps_The_Order()
    {
        // The method group is in code every build compiles; built with FOO it names Lib's Sub,
        // whose parameters would move under the delegate's call.
        string[] before =
        [
            """
            namespace Lib
            {
                public static class LibExtensions
                {
                    public static int Sub(this string start, int minuend, int amount) => minuend - amount;
                }
            }

            namespace Tools
            {
                public static class ToolExtensions
                {
                    public static int Sub(this string start, int count, int total) => total - count;
                }
            }
            """,
            """
            using Tools;

            namespace App
            {
            #if FOO
                using Lib;
            #endif

                public static class Probe
                {
                    public static string Run()
                    {
                        System.Func<int, int, int> sub = "".Sub;
                        return sub(10, 3).ToString();
                    }
                }
            }
            """
        ];

        var output
            = Reordered(
                before[0],
                before[1]);

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "FOO"),
                Executed
                    .Run(
                        output,
                        "FOO"));
    }

    [Fact]
    public void A_Call_Two_Builds_Bind_Apart_Inside_Another_Leaves_The_Outer_One_Reordered()
    {
        string[] before =
        [
            """
            static class Calc
            {
                public static long Sub(long minuend, long amount) => minuend - amount;
            #if FOO
                public static int Sub(int count, int total) => total;
            #endif
                public static long Mul(long right, long left) => left * right;
            }
            """,
            """
            public static class Probe
            {
                public static string Run() => Calc.Mul(Calc.Sub(10, 3), 2).ToString();
            }
            """
        ];

        var output
            = Reordered(
                before[0],
                before[1]);

        Assert
            .Equal(
                """
                public static class Probe
                {
                    public static string Run() => Calc.Mul(2, Calc.Sub(10, 3)).ToString();
                }
                """,
                output[1]);

        AssertSameResults(
            output,
            before);

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "FOO"),
                Executed
                    .Run(
                        output,
                        "FOO"));
    }

    [Fact]
    public void A_Call_In_One_Branch_That_An_Overload_In_Another_Takes_Over_Keeps_The_Order()
    {
        // No build compiles either branch; one with BAR and FOO compiles both.
        string[] before =
        [
            """
            static class Calc
            {
                public static long Sub(long minuend, long amount) => minuend - amount;
            #if FOO
                public static int Sub(int count, int total) => total;
            #endif
            }
            """,
            """
            public static class Probe
            {
            #if BAR
                public static string Run() => Calc.Sub(10, 3).ToString();
            #endif
            }
            """
        ];

        var rewrites
            = WholeSetParameterReorder
                .Run(
                    TargetsModel(
                        before[0],
                        before[1],
                        (
                            "net10.0",
                            [])));

        string[] after =
        [
            rewrites
                .GetValueOrDefault(
                    CalcPath)
                ?? before[0],
            rewrites
                .GetValueOrDefault(
                    UsePath)
                ?? before[1]
        ];

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "BAR"),
                Executed
                    .Run(
                        after,
                        "BAR"));

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "BAR",
                        "FOO"),
                Executed
                    .Run(
                        after,
                        "BAR",
                        "FOO"));
    }

    [Fact]
    public void A_Branch_Only_A_Build_With_Two_Symbols_Compiles_Is_Rewritten_And_Not_Reported()
    {
        // With FOO alone the second branch does not parse; with FOO and BAR the first compiles.
        List<InactiveCodeWarning> warnings
            = new();

        var output
            = Reordered(
                warnings,
                """
                static class Calc
                {
                    public static int Sub(int minuend, int amount) => minuend - amount;
                #if FOO && BAR
                    public static int Twice(int value) => value * 2;
                #endif
                }
                """,
                """
                class Use
                {
                #if FOO
                    int Run() => Calc.Sub(10, 3);
                #endif
                #if FOO && !BAR
                    int Broken() => ;
                #endif
                }
                """);

        Assert
            .Contains(
                "Calc.Sub(3, 10)",
                output[1]);

        Assert
            .Empty(
                warnings);
    }

    [Fact]
    public void A_Method_Group_Whose_Receiver_Is_In_A_Branch_Keeps_The_Order()
    {
        string[] before =
        [
            """
            static class Calc
            {
                public static int Sub(int minuend, int amount) => minuend - amount;
            }

            static class Other
            {
                public static int Sub(int count, int total) => total - count;
            }
            """,
            """
            public static class Probe
            {
                public static string Run()
                {
                    System.Func<int, int, int> sub =
            #if FOO
                        Calc
            #else
                        Other
            #endif
                        .Sub;
                    return sub(10, 3).ToString();
                }
            }
            """
        ];

        var output
            = Reordered(
                before[0],
                before[1]);

        AssertSameResults(
            output,
            before);

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "FOO"),
                Executed
                    .Run(
                        output,
                        "FOO"));
    }

    [Fact]
    public void An_Overload_In_A_Branch_Of_A_Referenced_Project_That_Takes_Over_A_Call_Keeps_The_Order()
    {
        // A build with FOO defines it for both projects: the call in App then binds to Lib's
        // int overload.
        const string lib
            = """
            public static class Calc
            {
                public static long Sub(long minuend, long amount) => minuend - amount;
            #if FOO
                public static int Sub(int count, int total) => total;
            #endif
            }
            """;

        AssertSameResultsAcrossProjects(
            lib,
            "FOO");
    }

    [Fact]
    public void An_Overload_A_Branch_Moves_Out_Of_A_Method_Body_Keeps_The_Order()
    {
        // The branch sits in Log's body, but its braces close Log and open Pad: built with FOO,
        // Lib declares the int overload, which takes over the call in App.
        const string lib
            = """
            public static class Calc
            {
                public static long Sub(long minuend, long amount) => minuend - amount;

                public static void Log()
                {
            #if FOO
                }

                public static int Sub(int count, int total) => total;

                static void Pad()
                {
            #endif
                }
            }
            """;

        AssertSameResultsAcrossProjects(
            lib,
            "FOO");
    }

    [Fact]
    public void A_Branch_Inside_A_Method_Of_A_Referenced_Project_Builds_No_Variant_Of_Its_Callers()
    {
        // What a method body compiles binds nothing in another project: only Lib is built with FOO.
        var (
            lib,
            app)
            = Projects(
                """
                public static class Calc
                {
                    public static long Sub(long minuend, long amount)
                    {
                #if FOO
                        System.Console.WriteLine(amount);
                #endif
                        return minuend - amount;
                    }
                }
                """);

        var inactiveCode
            = InactiveCodeVariants
                .For(
                    [
                        lib,
                        app
                    ]);

        Assert
            .Equal(
                [
                    0
                ],
                inactiveCode
                    .Variants
                    .Select(
                        variant => variant
                            .Base));
    }

    [Fact]
    public void An_Overload_Only_A_Debug_Build_Declares_Keeps_The_Order_For_A_Release_Build()
    {
        string[] before =
        [
            """
            public static class Calc
            {
                public static long Sub(long minuend, long amount) => minuend - amount;
            #if DEBUG
                public static int Sub(int count, int total) => total;
            #endif
            }
            """,
            AppProbe
        ];

        var rewrites
            = WholeSetParameterReorder
                .Run(
                    TargetsModel(
                        before[0],
                        before[1],
                        (
                            "net10.0",
                            [
                                "DEBUG"
                            ])));

        string[] after =
        [
            rewrites
                .GetValueOrDefault(
                    CalcPath)
                ?? before[0],
            rewrites
                .GetValueOrDefault(
                    UsePath)
                ?? before[1]
        ];

        AssertSameResults(
            after,
            before);

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "DEBUG"),
                Executed
                    .Run(
                        after,
                        "DEBUG"));
    }

    [Fact]
    public void A_Call_In_A_Branch_Inside_A_Lambda_Argument_Is_Rewritten_With_The_Call_Around_It()
    {
        // Every build reorders Apply's arguments alike; only a build with FOO compiles Sub's.
        string[] before =
        [
            """
            static class Calc
            {
                public static int Sub(int minuend, int amount) => minuend - amount;

                public static int Apply(System.Func<int> right, int left) => right() + left;
            }
            """,
            """
            public static class Probe
            {
                public static string Run() => Calc.Apply(() =>
                {
            #if FOO
                    return Calc.Sub(10, 3);
            #else
                    return 1;
            #endif
                }, 2).ToString();
            }
            """
        ];

        var output
            = Reordered(
                before[0],
                before[1]);

        Assert
            .Contains(
                "Calc.Apply(2, () =>",
                output[1]);

        Assert
            .Contains(
                "return Calc.Sub(3, 10);",
                output[1]);

        AssertSameResults(
            output,
            before);

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "FOO"),
                Executed
                    .Run(
                        output,
                        "FOO"));
    }

    [Fact]
    public void Symbols_Past_The_Combined_Limit_Are_Switched_One_At_A_Time_With_One_Warning()
    {
        // Five symbols: each is switched alone, so A's overload still keeps Sub's order while Div
        // is reordered, and the two target frameworks' compilations report the same code once.
        string[] before =
        [
            """
            static class Calc
            {
                public static long Sub(long minuend, long amount) => minuend - amount;
                public static long Div(long numerator, long denominator) => numerator / denominator;
            #if A
                public static int Sub(int count, int total) => total;
            #endif
            #if B
                public static int Twice(int value) => value * 2;
            #endif
            #if C
                public static int Thrice(int value) => value * 3;
            #endif
            #if D
                public static int Half(int value) => value / 2;
            #endif
            #if E
                public static int Third(int value) => value / 3;
            #endif
            }
            """,
            """
            public static class Probe
            {
                public static string Run() => $"{Calc.Sub(10, 3)} {Calc.Div(12, 4)}";
            }
            """
        ];

        List<InactiveCodeWarning> warnings
            = new();

        var rewrites
            = WholeSetParameterReorder
                .Run(
                    workspaceModel: TargetsModel(
                        before[0],
                        before[1],
                        (
                            "net8.0",
                            []),
                        (
                            "net10.0",
                            [])),
                    warnings: warnings);

        string[] after =
        [
            rewrites
                .GetValueOrDefault(
                    CalcPath)
                ?? before[0],
            rewrites
                .GetValueOrDefault(
                    UsePath)
                ?? before[1]
        ];

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        "A"),
                Executed
                    .Run(
                        after,
                        "A"));

        Assert
            .Contains(
                "Calc.Div(4, 12)",
                after[1]);

        var warning
            = Assert
                .Single(
                    warnings);

        Assert
            .Equal(
                (
                    CalcPath,
                    5),
                (
                    warning
                        .Path,
                    warning
                        .Line));

        Assert
            .Contains(
                "5 #if symbols (A, B, C, D, E)",
                warning
                    .Message);
    }

    private const string Extensions
        = """
        static class Exts
        {
            extension(int start)
            {
                public long Sub(long minuend, long amount) => minuend - amount;
            }

        #if FOO
            public static int Sub(int start, int count, int total) => total;
        #endif
        }

        static class Calc
        {
            public static long Div(long numerator, long denominator) => numerator / denominator;
        }
        """;

    private const string ExtensionProbe
        = """
        public static class Probe
        {
            public static string Run() => $"{Exts.Sub(0, 10, 3)} {Calc.Div(12, 4)}";
        }
        """;

    private const string AppProbe
        = """
        public static class Probe
        {
            public static string Run() => Calc.Sub(10, 3).ToString();
        }
        """;

    // The program computes what it computed before csf, built with no symbols.
    private static void AssertSameResults(
        IReadOnlyList<string> after,
        IReadOnlyList<string> before)
        => Assert
            .Equal(
                Executed
                    .Run(
                        before),
                Executed
                    .Run(
                        after));

    // Lib and App reordered as two projects compute what they computed before, built with no
    // symbols and with the symbol.
    private static void AssertSameResultsAcrossProjects(
        string lib,
        string symbol)
    {
        var rewrites
            = WholeSetParameterReorder
                .Run(
                    ProjectsModel(
                        lib));

        string[] before =
        [
            lib,
            AppProbe
        ];

        string[] after =
        [
            rewrites
                .GetValueOrDefault(
                    LibPath)
                ?? lib,
            rewrites
                .GetValueOrDefault(
                    AppPath)
                ?? AppProbe
        ];

        AssertSameResults(
            after,
            before);

        Assert
            .Equal(
                Executed
                    .Run(
                        before,
                        symbol),
                Executed
                    .Run(
                        after,
                        symbol));
    }

    private static readonly string Root
        = Path
            .Combine(
                Path.GetTempPath(),
                "csf-inactive-code");

    private static readonly string CalcPath
        = Path
            .Combine(
                Root,
                "Calc.cs");

    private static readonly string UsePath
        = Path
            .Combine(
                Root,
                "Use.cs");

    private static readonly string LibPath
        = Path
            .Combine(
                Root,
                "Lib",
                "Calc.cs");

    private static readonly string AppPath
        = Path
            .Combine(
                Root,
                "App",
                "Probe.cs");

    // Two projects, App referencing Lib, each built for one target framework with no symbols:
    // Lib holds the given code, App calls Calc.Sub(10, 3).
    private static (CSharpCompilation Lib, CSharpCompilation App) Projects(
        string lib)
    {
        var references
            = FileSetCompilation
                .Create(
                    [])
                .References;

        var libCompilation
            = CSharpCompilation
                .Create(
                    "Lib",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                lib,
                                path: LibPath)
                    ],
                    references,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        return (
            libCompilation,
            CSharpCompilation
                .Create(
                    "App",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                AppProbe,
                                path: AppPath)
                    ],
                    [
                        ..references,
                        libCompilation
                            .ToMetadataReference()
                    ],
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary)));
    }

    private static WorkspaceModel ProjectsModel(
        string lib)
    {
        var (
            libCompilation,
            appCompilation)
            = Projects(
                lib);

        return new(
            Compilations: [
                ProjectCompilationFactory
                    .Of(
                        libCompilation,
                        Path
                            .Combine(
                                Root,
                                "Lib",
                                "Lib.csproj"),
                        new TargetFramework(
                            "net10.0")),
                ProjectCompilationFactory
                    .Of(
                        appCompilation,
                        Path
                            .Combine(
                                Root,
                                "App",
                                "App.csproj"),
                        new TargetFramework(
                            "net10.0"))
            ],
            FormattingScope: [
                LibPath,
                AppPath
            ],
            Universe: [
                LibPath,
                AppPath
            ]);
    }

    private static string[] Reordered(
        string first,
        string second)
        => Reordered(
            new List<InactiveCodeWarning>(),
            first,
            second);

    private static string[] Reordered(
        List<InactiveCodeWarning> warnings,
        string first,
        string second)
        => WholeSetParameterReorder
            .Run(
                [
                    new WholeSetParameterReorder.FileText(
                        "first.cs",
                        first),
                    new WholeSetParameterReorder.FileText(
                        "second.cs",
                        second),
                ],
                warnings)
            .Select(
                file => file
                    .Source)
            .ToArray();

    // One project, one target framework, the given symbols defined.
    private static WorkspaceModel Model(
        string use,
        params string[] symbols)
        => TargetsModel(
            Calc,
            use,
            (
                "net10.0",
                symbols));

    // One project with a compilation per target framework, each with its own symbols defined.
    private static WorkspaceModel TargetsModel(
        string calc,
        string use,
        params (string Framework, string[] Symbols)[] targets)
    {
        ProjectFile projectFile
            = new(
                CompileFiles: [
                    CalcPath,
                    UsePath
                ],
                ConditionalDefineConstants: [],
                DefineConstants: [],
                ImplicitUsingsEnabled: false,
                InternalsVisibleToAssemblies: [],
                LangVersions: new Dictionary<TargetFramework, string>(),
                NullableContextOptions: NullableContextOptions.Disable,
                ProjectFilePath: Path
                    .Combine(
                        Root,
                        "P.csproj"),
                ProjectReferences: [],
                TargetFrameworks: [
                    ..targets
                        .Select(
                            target => new TargetFramework(
                                target
                                    .Framework))
                ]);

        return new(
            Compilations: [
                ..targets
                    .Select(
                        target =>
                            {
                                var parseOptions
                                    = CSharpParseOptions
                                        .Default
                                        .WithPreprocessorSymbols(
                                            target
                                                .Symbols);

                                return new ProjectCompilation(
                                    FileSetCompilation
                                        .Create(
                                            [
                                                CSharpSyntaxTree
                                                    .ParseText(
                                                        calc,
                                                        parseOptions,
                                                        CalcPath),
                                                CSharpSyntaxTree
                                                    .ParseText(
                                                        use,
                                                        parseOptions,
                                                        UsePath),
                                            ]),
                                    projectFile,
                                    new TargetFramework(
                                        target
                                            .Framework));
                            })
            ],
            FormattingScope: [
                CalcPath,
                UsePath
            ],
            Universe: [
                CalcPath,
                UsePath
            ]);
    }
}
