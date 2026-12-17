using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Tests for the whole-set parameter-reorder pre-pass: it reorders parameter
/// declarations AND every call site in the file set, and skips any method whose
/// references it cannot confidently rewrite (the safety gate).
/// </summary>
public sealed class WholeSetParameterReorderTests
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
    public void A_Generic_Method_Group_Blocks_Reorder()
    {
        // #275 shape 1: the gate's bare-name case matched IdentifierNameSyntax
        // only, so a GENERIC method group (`H.Run<string>` as a delegate) fell
        // through — the declaration reordered and the group's delegate type no
        // longer matched (CS0123). Same family as the bare `H.Run` block below.
        const string source
            = """
            using System;
            public static class H
            {
                public static void Run<T>(T value, int count) { }
            }
            public class U
            {
                Action<string, int> a = H.Run<string>;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void Run<T>(T value, int count)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void A_Method_Group_In_One_File_Blocks_Reorder_Despite_A_Plain_Call_Elsewhere()
    {
        // The whole-set gate sees the method-group use in the other file and skips F,
        // so even the plain call site is left untouched — correctness over coverage.
        const string declaring
            = """public class C { public void F(int z, int a) { } }""";

        const string usingFile
            = """
            using System;
            class D
            {
                void Plain(C c) { c.F(1, 2); }
                Action<int, int> Group(C c) => c.F;
            }
            """;

        (
            string rewrittenDeclaring,
            string rewrittenUsing)
            = RunTwo(
                declaring,
                usingFile);

        Assert
            .Contains(
                "void F(int z, int a)",
                rewrittenDeclaring);

        Assert
            .Contains(
                "c.F(1, 2)",
                rewrittenUsing);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenUsing);
    }

    [Fact]
    public void A_Method_Implementing_Two_Interface_Members_Blocks_Every_Linked_Family()
    {
        // The private-codebase CustomerEmailSender shape (#272): ONE class method
        // implicitly implements a same-signature member of TWO interfaces. The
        // interfaces name their parameters differently, so their alphabetical
        // permutations disagree (ICustomerEmailSender swaps, INotificationSender is
        // already canonical). The three members are fused into one reorder group
        // through the shared implementation; the per-family plan cannot reorder
        // them as one unit, so every linked family must be blocked — nothing moves.
        const string notificationInterface
            = """
            public class Identity { }
            public interface INotificationSender
            {
                void SendNotification(Identity identity, string replacedEmail);
            }
            """;

        const string senderInterface
            = """
            public interface ICustomerEmailSender
            {
                void SendNotification(Identity identity, string email);
            }
            """;

        const string implementer
            = """
            public class CustomerEmailSender : INotificationSender, ICustomerEmailSender
            {
                public void SendNotification(Identity identity, string replacedEmail) { }
            }
            """;

        var output
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "notification.cs",
                            notificationInterface),
                        new WholeSetParameterReorder.FileText(
                            "sender.cs",
                            senderInterface),
                        new WholeSetParameterReorder.FileText(
                            "implementer.cs",
                            implementer),
                    ]);

        Assert
            .Contains(
                "SendNotification(Identity identity, string replacedEmail)",
                output[0]
                    .Source);

        Assert
            .Contains(
                "SendNotification(Identity identity, string email)",
                output[1]
                    .Source);

        Assert
            .Contains(
                "SendNotification(Identity identity, string replacedEmail)",
                output[2]
                    .Source);

        AssertCompiles(
            output[0]
                .Source,
            output[1]
                .Source,
            output[2]
                .Source);
    }

    [Fact]
    public void A_Mocked_Indexer_Setup_Blocks_The_Indexer_Familys_Reorder()
    {
        // Escape 1 (#285 round 2): a MULTI-PARAMETER indexer is referenced by ELEMENT
        // ACCESS (`mock[a, b]`), not by an invocation. An NSubstitute-style
        // `mock[a, b].Returns(x => x.ArgAt<T>(0))` setup reads the mocked call's slots
        // BY POSITIONAL INDEX, so reordering the indexer's parameters (and thus the
        // element-access arguments) would misalign them. Nothing may move.
        const string declaring
            = """
            public interface IGrid
            {
                string this[int zebra, int alpha] { get; }
            }

            public class Grid : IGrid
            {
                public string this[int zebra, int alpha] => alpha.ToString();
            }
            """;

        const string usingFile
            = """
            using System;

            public interface ICallInfo
            {
                T ArgAt<T>(int position);
            }

            public static class SubstituteExtensions
            {
                public static void Returns<T>(this T value, Func<ICallInfo, T> returnThis) { }
            }

            public class GridTests
            {
                public void Setup(IGrid mock)
                {
                    mock[1, 2].Returns(x => x.ArgAt<string>(0));
                }
            }
            """;

        (
            string rewrittenDeclaring,
            string rewrittenUsing)
            = RunTwo(
                declaring,
                usingFile);

        Assert
            .Contains(
                "this[int zebra, int alpha]",
                rewrittenDeclaring);

        Assert
            .Contains(
                "mock[1, 2]",
                rewrittenUsing);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenUsing);
    }

    [Fact]
    public void A_Named_Method_Forwarder_Blocks_The_Familys_Reorder()
    {
        // Escape 2 (#285 round 2): the forwarding callback is a NAMED METHOD passed as
        // `Returns(Forward)`, so the CallInfo (`call`) is an ordinary method parameter,
        // not a lambda parameter. The candidate call inside the forwarder still reads
        // the mocked slots by positional index, so the family must be vetoed.
        const string declaring
            = """
            public interface IShareService
            {
                string MakeSlices(int minSlicesToRecover, int slicesToMake, string secret);
            }

            public class ShareService : IShareService
            {
                public string MakeSlices(int minSlicesToRecover, int slicesToMake, string secret) => secret;
            }
            """;

        const string usingFile
            = """
            using System;

            public interface ICallInfo
            {
                T ArgAt<T>(int position);
            }

            public static class SubstituteExtensions
            {
                public static void Returns<T>(this T value, Func<ICallInfo, T> returnThis) { }
            }

            public class ShareServiceTests
            {
                private readonly ShareService realService = new ShareService();

                public string Forward(ICallInfo call)
                    => realService.MakeSlices(call.ArgAt<int>(0), call.ArgAt<int>(1), call.ArgAt<string>(2));

                public void Setup(IShareService mock)
                {
                    mock.MakeSlices(1, 2, "s").Returns(Forward);
                }
            }
            """;

        (
            string rewrittenDeclaring,
            string rewrittenUsing)
            = RunTwo(
                declaring,
                usingFile);

        Assert
            .Contains(
                "MakeSlices(int minSlicesToRecover, int slicesToMake, string secret)",
                rewrittenDeclaring);

        Assert
            .Contains(
                """realService.MakeSlices(call.ArgAt<int>(0), call.ArgAt<int>(1), call.ArgAt<string>(2))""",
                rewrittenUsing);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenUsing);
    }

    [Fact]
    public void A_New_Hiding_Method_With_Different_Parameter_Names_Blocks_The_Hidden_Family()
    {
        // The corpus TryParse shape: D.M `new`-hides B.M (same parameter types). Their
        // names differ, so B.M's alphabetical permutation swaps while D.M's is the
        // identity. Reordering B.M alone silently changes what the hider hides
        // (CS0109 — warning-level only, so AssertCompiles cannot catch it): the
        // hider and the hidden member are one linked group and must be vetoed.
        const string source
            = """
            public class B
            {
                public void M(string zebra, int apple) { }
            }
            public class D : B
            {
                public new void M(string alpha, int beta) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void M(string zebra, int apple)",
                output);

        Assert
            .Contains(
                "new void M(string alpha, int beta)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void A_Partial_Indexer_Reorders_Both_Halves_Consistently_And_Idempotently()
    {
        // Shape 6 from the reorder audit: C# 13 partial indexers have the same
        // two-distinct-symbols problem as partial methods. Without part
        // unification the halves oscillate between passes exactly like shape 5b.
        const string definitionHalf
            = """public partial class C { public partial int this[string b, int a] { get; } }""";

        const string implementationHalf
            = """public partial class C { public partial int this[string a, int b] { get => 0; } }""";

        var passOne
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "definition.cs",
                            definitionHalf),
                        new WholeSetParameterReorder.FileText(
                            "implementation.cs",
                            implementationHalf)
                    ]);

        var passTwo
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "definition.cs",
                            passOne[0]
                                .Source),
                        new WholeSetParameterReorder.FileText(
                            "implementation.cs",
                            passOne[1]
                                .Source)
                    ]);

        Assert
            .Equal(
                passOne[0]
                    .Source,
                passTwo[0]
                    .Source);

        Assert
            .Equal(
                passOne[1]
                    .Source,
                passTwo[1]
                    .Source);

        AssertCompiles(
            passOne[0]
                .Source,
            passOne[1]
                .Source);
    }

    [Fact]
    public void A_Partial_Method_Implementing_An_Interface_Reorders_Both_Halves_With_The_Interface()
    {
        // Shape 5a from the reorder audit: a partial method's two halves are
        // DISTINCT Roslyn symbols. The definition half roots at the interface
        // member; without part unification the implementation half roots at
        // ITSELF, gets an independent permutation, and the halves' parameter
        // types diverge (CS8795) while the interface goes unimplemented (CS0535).
        // Both halves must follow the interface root's ordering positionally.
        const string interfaceSource
            = """public interface ISender { void Send(int identity, string email); }""";

        const string definitionHalf
            = """
            public partial class Sender : ISender
            {
                public partial void Send(int identity, string replacedEmail);
            }
            """;

        const string implementationHalf
            = """
            public partial class Sender
            {
                public partial void Send(int identity, string replacedEmail) { }
            }
            """;

        var output
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "isender.cs",
                            interfaceSource),
                        new WholeSetParameterReorder.FileText(
                            "definition.cs",
                            definitionHalf),
                        new WholeSetParameterReorder.FileText(
                            "implementation.cs",
                            implementationHalf),
                    ]);

        Assert
            .Contains(
                "Send(string email, int identity)",
                output[0]
                    .Source);

        Assert
            .Contains(
                "Send(string replacedEmail, int identity)",
                output[1]
                    .Source);

        Assert
            .Contains(
                "Send(string replacedEmail, int identity)",
                output[2]
                    .Source);

        AssertCompiles(
            output[0]
                .Source,
            output[1]
                .Source,
            output[2]
                .Source);
    }

    [Fact]
    public void A_Plain_Lambda_Argument_Without_A_Positional_Accessor_Still_Reorders()
    {
        // The negative guard for the #285 veto: an ordinary lambda argument carries
        // no positional accessor, so the family must still reorder — the veto is
        // scoped to positional-accessor shapes, not to lambdas in general.
        const string source
            = """
            using System;
            class C
            {
                int Apply(int z, Func<int, int> a) => a(z);
                int Use() => Apply(5, x => x + 1);
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Matches(
                @"Apply\(Func<int, int> a,\s*int z\)",
                output);

        Assert
            .Matches(
                @"Apply\(x => x \+ 1,\s*5\)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void A_Plain_Partial_Method_Reorders_Both_Halves_Consistently_And_Idempotently()
    {
        // Shape 5b from the reorder audit: the halves share one family KEY (same
        // doc-comment ID) but are distinct symbols with different parameter
        // names. Without part unification the not-yet-alphabetical half wins the
        // key each pass and swaps BOTH halves back and forth forever. With
        // unification the definition half is the root: one permutation, applied
        // to both halves once, then a fixpoint.
        const string definitionHalf
            = """public partial class C { public partial void M(string b, int a); }""";

        const string implementationHalf
            = """public partial class C { public partial void M(string a, int b) { } }""";

        var passOne
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "definition.cs",
                            definitionHalf),
                        new WholeSetParameterReorder.FileText(
                            "implementation.cs",
                            implementationHalf)
                    ]);

        var passTwo
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "definition.cs",
                            passOne[0]
                                .Source),
                        new WholeSetParameterReorder.FileText(
                            "implementation.cs",
                            passOne[1]
                                .Source)
                    ]);

        Assert
            .Equal(
                passOne[0]
                    .Source,
                passTwo[0]
                    .Source);

        Assert
            .Equal(
                passOne[1]
                    .Source,
                passTwo[1]
                    .Source);

        AssertCompiles(
            passOne[0]
                .Source,
            passOne[1]
                .Source);
    }

    [Fact]
    public void A_Positional_Data_Attribute_On_Either_Partial_Half_Excludes_The_Family()
    {
        // Shape 5c from the reorder audit: partial-half attributes are MERGED in
        // metadata, so a [Theory]/[InlineData] on the IMPLEMENTATION half is just
        // as positional a contract as one on the definition half. Neither half
        // may reorder when either half carries a data attribute.
        const string source
            = """
            public partial class C
            {
                public partial void T(string b, string a);
            }
            public partial class C
            {
                [Xunit.Theory]
                [Xunit.InlineData("x", "y")]
                public partial void T(string b, string a) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .DoesNotContain(
                "T(string a, string b)",
                output);
    }

    [Fact]
    public void A_Required_CancellationToken_Closes_The_Required_Group_Before_Optionals()
    {
        // Required group alphabetised (a, z), then the required CancellationToken closing
        // the required group, then the optional group alphabetised (p, q). The token must
        // NOT trail the optionals — that leaves an optional ahead of a required param (CS1737).
        const string source
            = """
            using System.Threading;
            class C { void F(int z, int a, CancellationToken ct, int q = 9, int p = 8) { } }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Matches(
                @"F\(int a,\s*int z,\s*CancellationToken ct,\s*int p = 8,\s*int q = 9\)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void A_Required_CancellationToken_Sorts_Before_The_Optional_Group()
    {
        // A CancellationToken with no default is a REQUIRED parameter: it sorts last
        // WITHIN the required group, before the optional group. Sorting it to the
        // absolute end would leave an optional parameter ahead of a required one (CS1737).
        var output
            = RunSingle(
                """
                using System.Threading;
                class C { void Run(CancellationToken cancellationToken, string name, int retries = 3) { } }
                """);

        Assert
            .Contains(
                "Run(string name, CancellationToken cancellationToken, int retries = 3)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Alphabetizes_The_Optional_Group_As_Its_Own_Block()
    {
        // The required group (z, a) and the optional group (q, p) are each sorted
        // alphabetically; the optional group stays after the required group.
        var output
            = RunSingle(
                """class C { void F(int z, int a, int q = 9, int p = 8) { } }""");

        Assert
            .Matches(
                @"F\(int a,\s*int z,\s*int p = 8,\s*int q = 9\)",
                output);
    }

    [Fact]
    public void An_ArgAt_Forwarding_Lambda_Blocks_The_Familys_Reorder()
    {
        // The private-codebase MakeSlices shape (#285): an NSubstitute-style
        // `.Returns(x => real.MakeSlices(x.ArgAt<int>(0), …))` forwarding lambda
        // reads the MOCKED call's arguments BY POSITIONAL INDEX. Permuting the
        // argument expressions re-pairs each index with the wrong slot type —
        // a clean build that throws InvalidCastException at runtime. The gate
        // must veto the whole family; nothing may move in either file.
        const string declaring
            = """
            public interface IShareService
            {
                string MakeSlices(int minSlicesToRecover, int slicesToMake, string secret);
            }

            public class ShareService : IShareService
            {
                public string MakeSlices(int minSlicesToRecover, int slicesToMake, string secret) => secret;
            }
            """;

        const string usingFile
            = """
            using System;

            public interface ICallInfo
            {
                T ArgAt<T>(int position);
            }

            public static class SubstituteExtensions
            {
                public static void Returns<T>(this T value, Func<ICallInfo, T> returnThis) { }
            }

            public class ShareServiceTests
            {
                public void Setup(IShareService mock, ShareService realService)
                {
                    mock.MakeSlices(1, 2, "s").Returns(x => realService.MakeSlices(x.ArgAt<int>(0), x.ArgAt<int>(1), x.ArgAt<string>(2)));
                }
            }
            """;

        (
            string rewrittenDeclaring,
            string rewrittenUsing)
            = RunTwo(
                declaring,
                usingFile);

        Assert
            .Contains(
                "MakeSlices(int minSlicesToRecover, int slicesToMake, string secret)",
                rewrittenDeclaring);

        Assert
            .Contains(
                "realService.MakeSlices(x.ArgAt<int>(0), x.ArgAt<int>(1), x.ArgAt<string>(2))",
                rewrittenUsing);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenUsing);
    }

    [Fact]
    public void An_ArgAt_In_A_Block_Lambda_Statement_Blocks_The_Familys_Reorder()
    {
        // Same hazard as the expression-lambda shape, but the positional reads
        // live in SEPARATE statements of a block-bodied lambda: the forwarding
        // call's own argument list contains no ArgAt, so the veto must scan the
        // enclosing lambda's whole body, not just the call's arguments.
        const string declaring
            = """
            public interface IShareService
            {
                string MakeSlices(int minSlicesToRecover, int slicesToMake, string secret);
            }

            public class ShareService : IShareService
            {
                public string MakeSlices(int minSlicesToRecover, int slicesToMake, string secret) => secret;
            }
            """;

        const string usingFile
            = """
            using System;

            public interface ICallInfo
            {
                T ArgAt<T>(int position);
            }

            public static class SubstituteExtensions
            {
                public static void Returns<T>(this T value, Func<ICallInfo, T> returnThis) { }
            }

            public class ShareServiceTests
            {
                public void Setup(IShareService mock, ShareService realService)
                {
                    mock.MakeSlices(1, 2, "s").Returns(x =>
                    {
                        var minShares = x.ArgAt<int>(0);
                        var shareCount = x.ArgAt<int>(1);
                        var secretText = x.ArgAt<string>(2);
                        return realService.MakeSlices(minShares, shareCount, secretText);
                    });
                }
            }
            """;

        (
            string rewrittenDeclaring,
            string rewrittenUsing)
            = RunTwo(
                declaring,
                usingFile);

        Assert
            .Contains(
                "MakeSlices(int minSlicesToRecover, int slicesToMake, string secret)",
                rewrittenDeclaring);

        Assert
            .Contains(
                "realService.MakeSlices(minShares, shareCount, secretText)",
                rewrittenUsing);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenUsing);
    }

    [Fact]
    public void An_ArgAt_Near_A_Setup_Call_Blocks_Even_When_The_Forwarding_Target_Is_Not_A_Candidate()
    {
        // Here only the SETUP call names the candidate — the forwarding lambda
        // calls a non-candidate helper. Reordering the setup's matcher arguments
        // alone still shifts the mocked call's slot order out from under the
        // lambda's ArgAt indices, so the veto must fire from the enclosing
        // statement, not just from the candidate call's own argument list.
        const string declaring
            = """
            public interface IShareService
            {
                string MakeSlices(int minSlicesToRecover, int slicesToMake, string secret);
            }
            """;

        const string usingFile
            = """
            using System;

            public interface ICallInfo
            {
                T ArgAt<T>(int position);
            }

            public static class SubstituteExtensions
            {
                public static void Returns<T>(this T value, Func<ICallInfo, T> returnThis) { }
            }

            public class ShareServiceTests
            {
                public string Combine(int first, int second, string third) => third;

                public void Setup(IShareService mock)
                {
                    mock.MakeSlices(1, 2, "s").Returns(x => Combine(x.ArgAt<int>(0), x.ArgAt<int>(1), x.ArgAt<string>(2)));
                }
            }
            """;

        (
            string rewrittenDeclaring,
            string rewrittenUsing)
            = RunTwo(
                declaring,
                usingFile);

        Assert
            .Contains(
                "MakeSlices(int minSlicesToRecover, int slicesToMake, string secret)",
                rewrittenDeclaring);

        Assert
            .Contains(
                "Combine(x.ArgAt<int>(0), x.ArgAt<int>(1), x.ArgAt<string>(2))",
                rewrittenUsing);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenUsing);
    }

    [Fact]
    public void An_Explicit_Reimplementation_In_A_Derived_Interface_Follows_The_Root_Interface()
    {
        // Shape 2b from the reorder audit: a default-interface-member explicit
        // REimplementation (`interface I2 : I1 { void I1.M(...) { } }`) lives in
        // an interface, which the family-root walk used to early-return — the
        // reimplementation self-rooted and reordered independently of I1.M
        // (CS0539). It must follow I1.M's ordering positionally.
        const string source
            = """
            public interface I1 { void M(int b, string a); }
            public interface I2 : I1 { void I1.M(int a, string b) { } }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void M(string a, int b)",
                output);

        Assert
            .Contains(
                "void I1.M(string b, int a)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void An_Indexer_Implementing_Two_Interface_Indexers_Blocks_Every_Linked_Family()
    {
        // The indexer variant of the #272 fusion shape: one class indexer
        // implicitly implements same-signature indexers of TWO interfaces whose
        // parameter names sort differently (IRow swaps, ICell is already
        // canonical). The fused families must all be blocked — nothing moves.
        const string source
            = """
            interface IRow { string this[int row, string col] { get; } }
            interface ICell { string this[int index, string name] { get; } }
            class Grid : IRow, ICell
            {
                public string this[int zebra, string apple] => apple;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "this[int row, string col]",
                output);

        Assert
            .Contains(
                "this[int index, string name]",
                output);

        Assert
            .Contains(
                "this[int zebra, string apple]",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void An_Interface_Indexer_With_An_Excluded_Implementer_Is_Blocked()
    {
        // Half-included INDEXER family: the interface indexer is a candidate, but
        // its implementer sits on a type with an unresolved base class and is
        // excluded per-member. The half-included pass compares family roots in
        // INDEXER-property space — an accessor-method root that is not mapped to
        // its owning indexer misses the match and the interface reorders alone
        // (CS0535).
        const string source
            = """
            interface IGrid { string this[int row, string col] { get; } }
            class Grid : Some.External.Unresolved, IGrid
            {
                public string this[int zebra, string apple] => apple;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "this[int row, string col]",
                output);

        Assert
            .Contains(
                "this[int zebra, string apple]",
                output);
    }

    [Fact]
    public void An_Object_Creation_That_Does_Not_Resolve_Keeps_Declaration_And_Call_Consistent()
    {
        // The argument `e` has a type from an unreferenced assembly, so the `new C`
        // call may not resolve to a constructor. The constructor declaration and
        // this call site must stay consistent — both reordered or neither —
        // otherwise the declaration moves, the call does not, and the result will
        // not compile.
        const string source
            = """
            using System;
            class C
            {
                public C(string message, Exception inner) { }
                C Make(Unreferenced.External.Error e) => new C("m", e);
            }
            """;

        var output
            = RunSingle(
                source);

        var declarationReordered
            = output
                .Contains(
                    "C(Exception inner, string message)",
                    StringComparison.Ordinal);

        var callReordered
            = output
                .Contains(
                    "new C(e, \"m\")",
                    StringComparison.Ordinal);

        Assert
            .Equal(
                declarationReordered,
                callReordered);
    }

    [Fact]
    public void An_Override_That_Also_Implements_An_Interface_Member_Blocks_Both_Families()
    {
        // D.M overrides B.M AND implements IThing.M — one method fusing TWO family
        // roots (the virtual base root and the interface member). B's parameter
        // names are already canonical (identity permutation) while IThing's swap,
        // so the fused group cannot reorder consistently; both families must be
        // blocked and nothing moves.
        const string source
            = """
            public interface IThing { void M(string zebra, int apple); }
            public class B { public virtual void M(string alpha, int beta) { } }
            public class D : B, IThing { public override void M(string alpha, int beta) { } }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void M(string zebra, int apple)",
                output);

        Assert
            .Contains(
                "virtual void M(string alpha, int beta)",
                output);

        Assert
            .Contains(
                "override void M(string alpha, int beta)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Explicit_Implementation_With_Different_Parameter_Names_Reorders_With_The_Interface()
    {
        // An explicit interface implementation names its parameters differently from
        // the interface; both must follow the ONE ordering computed from the family
        // root (the interface member), applied positionally, or CS0539 follows.
        const string interfaceSource
            = """
            public class Identity { }
            public interface ISender { void Send(Identity identity, string email); }
            """;

        const string implementerSource
            = """
            public class Sender : ISender
            {
                void ISender.Send(Identity identity, string replacedEmail) { }
            }
            """;

        (
            string rewrittenInterface,
            string rewrittenImplementer)
            = RunTwo(
                interfaceSource,
                implementerSource);

        Assert
            .Contains(
                "Send(string email, Identity identity)",
                rewrittenInterface);

        Assert
            .Contains(
                "Send(string replacedEmail, Identity identity)",
                rewrittenImplementer);

        AssertCompiles(
            rewrittenInterface,
            rewrittenImplementer);
    }

    [Fact]
    public void Generic_Base_And_Concrete_Substituted_Override_Stay_Consistent()
    {
        // Serilog JsonValueFormatter: the override substitutes the base's type
        // parameters with concrete types (Visitor<TextWriter, bool>). Its parameters
        // must reorder together with the abstract base, or the override's signature
        // desyncs from the reordered base (CS0115 / CS0534).
        const string baseSource
            = """
            public abstract class Visitor<TState, TResult>
            {
                protected abstract TResult VisitValue(TState state, string data);
            }
            """;

        const string derivedSource
            = """
            using System.IO;
            public class Formatter : Visitor<TextWriter, bool>
            {
                protected override bool VisitValue(TextWriter state, string data) => true;
            }
            """;

        (
            string rewrittenBase,
            string rewrittenDerived)
            = RunTwo(
                baseSource,
                derivedSource);

        AssertCompiles(
            rewrittenBase,
            rewrittenDerived);
    }

    [Fact]
    public void Generic_Base_With_Two_Overrides_One_Substituted_Stay_Consistent()
    {
        // Exact Serilog shape: one abstract base, an override that fully substitutes
        // the type parameters (JsonValueFormatter : Visitor<TextWriter, bool>) and a
        // second override that keeps one type parameter open (Rewriter<TState>). All
        // three must reorder together (CS0115 / CS0534 otherwise).
        const string baseSource
            = """
            public class DictionaryValue { }
            public class LogEventPropertyValue { }
            public abstract class Visitor<TState, TResult>
            {
                protected abstract TResult VisitDictionaryValue(TState state, DictionaryValue dictionary);
            }
            """;

        const string concreteOverride
            = """
            using System.IO;
            public class JsonFormatter : Visitor<TextWriter, bool>
            {
                protected override bool VisitDictionaryValue(TextWriter state, DictionaryValue dictionary) => true;
            }
            """;

        const string openOverride
            = """
            public abstract class Rewriter<TState> : Visitor<TState, LogEventPropertyValue>
            {
                protected override LogEventPropertyValue VisitDictionaryValue(TState state, DictionaryValue dictionary) => null;
            }
            """;

        var output
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "base.cs",
                            baseSource),
                        new WholeSetParameterReorder.FileText(
                            "concrete.cs",
                            concreteOverride),
                        new WholeSetParameterReorder.FileText(
                            "open.cs",
                            openOverride),
                    ]);

        AssertCompiles(
            output[0]
                .Source,
            output[1]
                .Source,
            output[2]
                .Source);
    }

    [Fact]
    public void Implicit_Implementation_With_Different_Parameter_Names_Reorders_With_The_Interface()
    {
        // The simplified #272 repro shape: an implicit implementation names its
        // second parameter differently from the interface. Both members must follow
        // the ONE ordering computed from the family root (the interface member),
        // applied positionally — an independent per-member alphabetization would
        // diverge and break the implementation (CS0535).
        const string interfaceSource
            = """
            public class Identity { }
            public interface ISender { void Send(Identity identity, string email); }
            """;

        const string implementerSource
            = """
            public class Sender : ISender
            {
                public void Send(Identity identity, string replacedEmail) { }
            }
            """;

        (
            string rewrittenInterface,
            string rewrittenImplementer)
            = RunTwo(
                interfaceSource,
                implementerSource);

        Assert
            .Contains(
                "Send(string email, Identity identity)",
                rewrittenInterface);

        Assert
            .Contains(
                "Send(string replacedEmail, Identity identity)",
                rewrittenImplementer);

        AssertCompiles(
            rewrittenInterface,
            rewrittenImplementer);
    }

    [Fact]
    public void Interface_Member_And_Implementer_Stay_Consistent()
    {
        const string interfaceSource
            = """public interface IFoo { void Bar(int z, int a); }""";

        const string implementerSource
            = """public class C : IFoo { public void Bar(int z, int a) { } }""";

        (
            string rewrittenInterface,
            string rewrittenImplementer)
            = RunTwo(
                interfaceSource,
                implementerSource);

        Assert
            .Matches(
                @"void Bar\(int a,\s*int z\)",
                rewrittenInterface);

        Assert
            .Matches(
                @"void Bar\(int a,\s*int z\)",
                rewrittenImplementer);

        AssertCompiles(
            rewrittenInterface,
            rewrittenImplementer);
    }

    [Fact]
    public void Keeps_This_Extension_Parameter_First()
    {
        var output
            = RunSingle(
                """static class C { public static void F(this int self, int z, int a) { } }""");

        Assert
            .Matches(
                @"F\(this int self,\s*int a,\s*int z\)",
                output);
    }

    [Fact]
    public void Leaves_A_Named_Argument_Call_Site_Untouched()
    {
        // Named binding is order-independent — the call needs no positional change.
        const string source
            = """
            class C
            {
                void F(int z, int a) { }
                void Caller() { F(a: 2, z: 1); }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void F(int a, int z)",
                output);

        Assert
            .Contains(
                "F(a: 2, z: 1)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Leaves_A_Single_Argument_Call_Whose_Parameter_Stays_First()
    {
        // The lone call `F(5)` binds `a`; after the reorder `a`'s new index is still 0,
        // so the argument may stay positional unchanged.
        const string source
            = """
            class C
            {
                void F(int a, int z = 7) { }
                void Caller() { F(5); }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void F(int a, int z = 7)",
                output);

        Assert
            .Contains(
                "F(5)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Leaves_Params_In_Place()
    {
        var output
            = RunSingle(
                """class C { void F(int z, int a, params int[] xs) { } }""");

        Assert
            .Matches(
                @"F\(int a,\s*int z,\s*params int\[\] xs\)",
                output);
    }

    [Fact]
    public void Leaves_Record_Primary_Constructor_Alone()
    {
        var output
            = RunSingle(
                "record R(int z, int a);");

        Assert
            .Contains(
                "record R(int z, int a)",
                output);
    }

    [Fact]
    public void Names_The_Arguments_Of_A_Reduced_Extension_Call_Only_Ahead_Of_Its_Params_Tail()
    {
        // A binding's parameter index counts the receiver of a reduced call. Until 2026-12-14
        // the params tail was found with the receiver taken off a second time, so the first
        // params argument was named and a positional one followed it:
        // `line.Plot(a: 2, b: 1, rest: 3, 4)`, CS1501.
        const string declaring
            = """
            public sealed class Line { }

            public static class Exts
            {
                public static string Plot(this Line line, int b, int a, params int[] rest) => "";
            }
            """;

        const string calling
            = """
            public static class Use
            {
                public static string Run(Line line) => line.Plot(b: 1, 2, 3, 4);
            }
            """;

        AssertCompiles(
            declaring,
            calling);

        (
            string rewrittenDeclaring,
            string rewrittenCalling)
            = RunTwo(
                declaring,
                calling);

        Assert
            .Contains(
                "Plot(this Line line, int a, int b, params int[] rest)",
                rewrittenDeclaring);

        Assert
            .Contains(
                "line.Plot(a: 2, b: 1, 3, 4)",
                rewrittenCalling);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenCalling);
    }

    [Fact]
    public void Pins_CancellationToken_Last_In_The_Required_Block()
    {
        const string source
            = """
            using System.Threading;
            class C { void F(CancellationToken ct, int b, int a) { } }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Matches(
                @"F\(int a,\s*int b,\s*CancellationToken ct\)",
                output);
    }

    [Fact]
    public void Reorder_Is_Idempotent_When_One_Family_Member_Is_Blocked()
    {
        // `nameof(IFoo.Bar)` blocks the interface member's candidate, but the
        // implementer C.Bar has no unrewritable reference. A signature family
        // must reorder atomically — all members or none — otherwise the family
        // goes inconsistent and a second pass oscillates the parameter order
        // forever (format(format(x)) != format(x)).
        const string interfaceSource
            = "public interface IFoo { void Bar(int zebra, int apple); }";

        const string implementerSource
            = """
            public class C : IFoo
            {
                public void Bar(int zebra, int apple)
                {
                }

                public string Marker => nameof(IFoo.Bar);
            }
            """;

        var passOne
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "i.cs",
                            interfaceSource),
                        new WholeSetParameterReorder.FileText(
                            "c.cs",
                            implementerSource)
                    ]);

        var passTwo
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            "i.cs",
                            passOne[0]
                                .Source),
                        new WholeSetParameterReorder.FileText(
                            "c.cs",
                            passOne[1]
                                .Source)
                    ]);

        Assert
            .Equal(
                passOne[0]
                    .Source,
                passTwo[0]
                    .Source);

        Assert
            .Equal(
                passOne[1]
                    .Source,
                passTwo[1]
                    .Source);
    }

    // --- declaration reordering --------------------------------------------------------
    [Fact]
    public void Reorders_A_Standalone_Methods_Required_Parameters()
    {
        var output
            = RunSingle(
                "class C { void F(int z, int a, int m) { } }");

        Assert
            .Matches(
                @"F\(int a,\s*int m,\s*int z\)",
                output);
    }

    [Fact]
    public void Reorders_Constructor_Parameters()
    {
        var output
            = RunSingle(
                "class C { public C(int z, int a) { } }");

        Assert
            .Matches(
                @"C\(int a,\s*int z\)",
                output);
    }

    [Fact]
    public void Reorders_Local_Function_Parameters()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    void Inner(int z, int a) { }
                    Inner(1, 2);
                }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void Inner(int a, int z)",
                output);

        // The local-function call site is reordered to match.
        Assert
            .Contains(
                "Inner(2, 1)",
                output);
    }

    [Fact]
    public void Rewrites_A_Base_Constructor_Initializer()
    {
        const string source
            = """
            class B { public B(int z, int a) { } }
            class D : B { public D() : base(1, 2) { } }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "public B(int a, int z)",
                output);

        Assert
            .Contains(
                "base(2, 1)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_Call_Site_In_Another_File_Of_The_Set()
    {
        const string declaring
            = """public class C { public void F(int z, int a) { } }""";

        const string calling
            = "class D { void M(C c) { c.F(1, 2); } }";

        (
            string rewrittenDeclaring,
            string rewrittenCalling)
            = RunTwo(
                declaring,
                calling);

        Assert
            .Contains(
                "void F(int a, int z)",
                rewrittenDeclaring);

        Assert
            .Contains(
                "c.F(2, 1)",
                rewrittenCalling);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenCalling);
    }

    [Fact]
    public void Rewrites_A_Call_That_Omits_Optionals_Via_Naming()
    {
        // The optional group (q, p) is alphabetised to (p, q). The call supplies `q`
        // but omits `p`, so a positional re-emit of `q`'s argument would bind to `p`
        // — the argument is converted to named form so it still binds `q`.
        const string source
            = """
            class C
            {
                void F(int a, int q = 9, int p = 8) { }
                void Caller() { F(1, 5); }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void F(int a, int p = 8, int q = 9)",
                output);

        Assert
            .Contains(
                "q: 5",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_Conditional_Element_Access()
    {
        // #275 shape 2: `g?[1, 2]` references the indexer through an
        // ElementBindingExpression — a distinct node the rewriter previously had
        // no visitor for, so the declaration reordered while the `?[…]` site
        // kept its old argument order.
        const string source
            = """
            class G
            {
                public int this[int z, int a] => z + a;
                static int Read(G g) => g?[1, 2] ?? 0;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "this[int a, int z]",
                output);

        Assert
            .Contains(
                "?[2, 1]",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_Mixed_Positional_And_Named_Call_Via_Naming()
    {
        // A mixed call is always safely rewritable: the positional `1` is converted
        // to its named form so it still binds to `z` after the reorder.
        const string source
            = """
            class C
            {
                void F(int z, int a) { }
                void Caller() { F(1, a: 2); }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void F(int a, int z)",
                output);

        Assert
            .Contains(
                "z: 1",
                output);

        Assert
            .Contains(
                "a: 2",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_Public_Constructor_And_Its_This_Initializer()
    {
        // Public members are in scope: a public constructor is reordered and its
        // chained `: this(...)` initializer is rewritten to bind identically.
        const string source
            = """
            public class C
            {
                public C(int value, int count) { }
                public C(int value) : this(value, 0) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "public C(int count, int value)",
                output);

        Assert
            .Contains(
                "this(0, value)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_Reduced_Extension_Method_Call_Site()
    {
        const string source
            = """
            static class Ext { public static int F(this string self, int z, int a) => z + a; }
            class C { int M() => "x".F(1, 2); }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "F(this string self, int a, int z)",
                output);

        // The reduced call drops the `this` receiver; only the (z, a) args swap.
        Assert
            .Contains(
                @""".F(2, 1)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_Single_Argument_Attribute_Whose_Parameter_Moved()
    {
        // The optional constructor group (q, p) alphabetises to (p, q). The lone
        // attribute argument `5` binds `q`; a positional re-emit would rebind it to
        // `p`, so the argument must become named.
        const string source
            = """
            using System;
            sealed class MarkAttribute : Attribute { public MarkAttribute(int q = 9, int p = 8) { } }
            [Mark(5)]
            class C { }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "public MarkAttribute(int p = 8, int q = 9)",
                output);

        Assert
            .Contains(
                "[Mark(q: 5)]",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_Single_Argument_Call_Whose_Parameter_Moved()
    {
        // The optional group (q, p) is alphabetised to (p, q). The lone call `G(5)`
        // binds `q`; after the reorder `q`'s new index is 1, so a positional re-emit
        // would silently rebind `5` to `p`. The argument must become named.
        const string source
            = """
            class C
            {
                void G(int q = 9, int p = 8) { }
                void Caller() { G(5); }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void G(int p = 8, int q = 9)",
                output);

        Assert
            .Contains(
                "G(q: 5)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_Target_Typed_New_Call_Site()
    {
        const string source
            = """
            class C
            {
                public C(int z, int a) { }
                static C Make() { C value = new(1, 2); return value; }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "public C(int a, int z)",
                output);

        Assert
            .Contains(
                "new(2, 1)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_This_Constructor_Initializer()
    {
        const string source
            = """
            class C
            {
                public C(int z, int a) { }
                public C() : this(1, 2) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "public C(int a, int z)",
                output);

        Assert
            .Contains(
                "this(2, 1)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_A_With_Element_Constructor_Call()
    {
        const string source
            = """
            using System.Collections.Generic;
            class Bag : List<int>
            {
                public Bag(int z, int a) { }
                static Bag Make() => [with(1, 2), 5];
            }
            """;

        const string expected
            = """
            using System.Collections.Generic;
            class Bag : List<int>
            {
                public Bag(int a, int z) { }
                static Bag Make() => [with(2, 1), 5];
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Equal(
                expected,
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_An_Abstract_Indexer_And_Its_Override_Together()
    {
        // The override branch of the same family-root walk: an abstract indexer and its
        // override must reorder together or CS0115/CS0534 follows.
        const string source
            = """
            abstract class Base
            {
                public abstract string this[int row, string col] { get; }
            }
            class Derived : Base
            {
                public override string this[int zebra, string apple] => apple;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "this[string col, int row]",
                output);

        Assert
            .Contains(
                "this[string apple, int zebra]",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_An_Attribute_Argument_List()
    {
        const string source
            = """
            using System;
            sealed class MarkAttribute : Attribute { public MarkAttribute(int z, int a) { } }
            [Mark(1, 2)]
            class C { }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "public MarkAttribute(int a, int z)",
                output);

        Assert
            .Contains(
                "[Mark(2, 1)]",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_An_Indexer_And_Its_Element_Access()
    {
        const string source
            = """
            class C
            {
                public int this[int z, int a] => z + a;
                int Read() => this[1, 2];
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "this[int a, int z]",
                output);

        Assert
            .Contains(
                "this[2, 1]",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_An_Interface_Indexer_And_Its_Implementation_Together()
    {
        // An interface indexer and its implementation share one signature family;
        // reordering one without the other is CS0535. The family-root walk must lift the
        // implementing indexer to the interface's family key so both reorder together.
        // The implementation's parameter names differ from the interface's, so an
        // independent alphabetical sort would diverge — proving the family root is used.
        const string source
            = """
            interface IFoo
            {
                string this[int row, string col] { get; }
            }
            class Foo : IFoo
            {
                public string this[int zebra, string apple] => apple;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "this[string col, int row]",
                output);

        Assert
            .Contains(
                "this[string apple, int zebra]",
                output);

        AssertCompiles(
            output);
    }

    // --- call-site rewriting -----------------------------------------------------------
    [Fact]
    public void Rewrites_An_Invocation_Call_Site()
    {
        const string source
            = """
            class C
            {
                void F(int z, int a) { }
                void Caller() { F(1, 2); }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void F(int a, int z)",
                output);

        Assert
            .Contains(
                "F(2, 1)",
                output);
    }

    [Fact]
    public void Rewrites_An_Object_Creation_Call_Site()
    {
        const string source
            = """
            class C
            {
                public C(int z, int a) { }
                static C Make() => new C(1, 2);
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "public C(int a, int z)",
                output);

        Assert
            .Contains(
                "new C(2, 1)",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_An_Object_Initializer_Indexer_Assignment()
    {
        // #275 shape 3: `new C { [1, 2] = 5 }` references the indexer through an
        // ImplicitElementAccess — same rewriter gap as the conditional access.
        const string source
            = """
            class C
            {
                public int this[int z, int a] { get => z + a; set { } }
                static C Make() => new C { [1, 2] = 5 };
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "this[int a, int z]",
                output);

        Assert
            .Contains(
                "[2, 1] = 5",
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_Both_Call_Forms_Of_An_Extension_Block_Indexer()
    {
        const string source
            = """
            class Grid { }
            static class Exts
            {
                extension(Grid grid)
                {
                    public int this[int row, int column] => row - column;
                }
            }
            class C
            {
                static readonly Grid Shared = new();
                static int Element() => Shared[1, 0];
                static int Accessor() => Exts.get_Item(Shared, 1, 0);
            }
            """;

        const string expected
            = """
            class Grid { }
            static class Exts
            {
                extension(Grid grid)
                {
                    public int this[int column, int row] => row - column;
                }
            }
            class C
            {
                static readonly Grid Shared = new();
                static int Element() => Shared[0, 1];
                static int Accessor() => Exts.get_Item(Shared, 0, 1);
            }
            """;

        AssertCompiles(
            source);

        var output
            = RunSingle(
                source);

        Assert
            .Equal(
                expected,
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_Both_Call_Forms_Of_An_Extension_Block_Method()
    {
        const string source
            = """
            using System.Collections.Generic;
            using System.Linq;
            static class Exts
            {
                extension<T>(IEnumerable<T> source)
                {
                    public T Pick(int zeta, int alpha) => source.ElementAt(zeta + alpha);
                }
            }
            class C
            {
                static int Reduced(int[] numbers) => numbers.Pick(2, 0);
                static int Static(int[] numbers) => Exts.Pick(numbers, 2, 0);
            }
            """;

        const string expected
            = """
            using System.Collections.Generic;
            using System.Linq;
            static class Exts
            {
                extension<T>(IEnumerable<T> source)
                {
                    public T Pick(int alpha, int zeta) => source.ElementAt(zeta + alpha);
                }
            }
            class C
            {
                static int Reduced(int[] numbers) => numbers.Pick(0, 2);
                static int Static(int[] numbers) => Exts.Pick(numbers, 0, 2);
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Equal(
                expected,
                output);

        AssertCompiles(
            output);
    }

    [Fact]
    public void Rewrites_Extension_Block_Calls_In_Another_File()
    {
        const string declaring
            = """
            class Grid { }
            static class Exts
            {
                extension(Grid grid)
                {
                    public int Pick(int zeta, int alpha) => zeta - alpha;
                    public int this[int row, int column] => row - column;
                }
            }
            """;

        const string calling
            = """
            class C
            {
                static readonly Grid Shared = new();
                static int Reduced() => Shared.Pick(2, 0);
                static int Static() => Exts.Pick(Shared, 2, 0);
                static int Element() => Shared[1, 0];
                static int Accessor() => Exts.get_Item(Shared, 1, 0);
            }
            """;

        AssertCompiles(
            declaring,
            calling);

        (
            string rewrittenDeclaring,
            string rewrittenCalling)
            = RunTwo(
                declaring,
                calling);

        Assert
            .Equal(
                """
                class Grid { }
                static class Exts
                {
                    extension(Grid grid)
                    {
                        public int Pick(int alpha, int zeta) => zeta - alpha;
                        public int this[int column, int row] => row - column;
                    }
                }
                """,
                rewrittenDeclaring);

        Assert
            .Equal(
                """
                class C
                {
                    static readonly Grid Shared = new();
                    static int Reduced() => Shared.Pick(0, 2);
                    static int Static() => Exts.Pick(Shared, 0, 2);
                    static int Element() => Shared[0, 1];
                    static int Accessor() => Exts.get_Item(Shared, 0, 1);
                }
                """,
                rewrittenCalling);

        AssertCompiles(
            rewrittenDeclaring,
            rewrittenCalling);
    }

    [Fact]
    public void Rewrites_Interface_Call_With_Out_Argument_And_This_Receiver()
    {
        // CsvHelper TypeConverterCache: a call through an interface variable
        // `factory.Create(type, this, out typeConverter)` whose declaration is reordered
        // must have its arguments rewritten too, or the positional `type`/`this` bind to
        // the swapped parameters (CS1503).
        const string source
            = """
            using System;
            public interface IFactory { bool Create(Type type, Cache cache, out Conv typeConverter); }
            public class Conv { }
            public class Cache
            {
                public bool M(IFactory factory, Type type, out Conv typeConverter)
                    => factory.Create(type, this, out typeConverter);
            }
            """;

        var output
            = RunSingle(
                source);

        AssertCompiles(
            output);
    }

    // --- workspace overload ------------------------------------------------------------
    [Fact]
    public void Run_Over_A_Workspace_Reorders_A_Declaration_And_Its_Cross_File_Caller()
    {
        const string declarationPath
            = "/repo/Lib.cs";

        const string callerPath
            = "/repo/App.cs";

        var declarationTree
            = CSharpSyntaxTree
                .ParseText(
                    "public class Lib { public static void M(int b, int a) { } }",
                    path: declarationPath);

        var callerTree
            = CSharpSyntaxTree
                .ParseText(
                    "class App { void Use() { Lib.M(1, 2); } }",
                    path: callerPath);

        var projectCompilation
            = ProjectCompilationFactory
                .Of(
                    FileSetCompilation
                        .Create(
                            [
                                declarationTree,
                                callerTree
                            ]),
                    "/repo/Lib.csproj",
                    new TargetFramework(
                        "net9.0"));

        WorkspaceModel workspaceModel
            = new(
                [
                    projectCompilation
                ],
                FormattingScope: [
                    callerPath
                ],
                Universe: [
                    callerPath,
                    declarationPath
                ]);

        var rewrites
            = WholeSetParameterReorder
                .Run(
                    workspaceModel);

        Assert
            .Contains(
                "M(int a, int b)",
                rewrites[declarationPath]);

        Assert
            .Contains(
                "Lib.M(2, 1)",
                rewrites[callerPath]);
    }

    [Fact]
    public void Skips_A_Collection_Builder_Method_Called_Through_A_With_Element()
    {
        // The caller never names Create, and the builder's span parameter must stay last.
        const string declaring
            = """
            using System;
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;
            [CollectionBuilder(typeof(Pile), "Create")]
            public class Pile : List<int>
            {
                public static Pile Create(int z, int a, ReadOnlySpan<int> items) => new();
            }
            """;

        const string calling
            = "class D { static Pile Make() => [with(1, 2), 5]; }";

        AssertCompiles(
            declaring,
            calling);

        Assert
            .Equal(
                (
                    declaring,
                    calling),
                RunTwo(
                    declaring,
                    calling));
    }

    [Fact]
    public void Skips_A_Method_Named_By_Nameof()
    {
        const string source
            = """
            class C
            {
                void F(int z, int a) { }
                string Name() => nameof(F);
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void F(int z, int a)",
                output);
    }

    [Fact]
    public void Skips_A_Method_On_A_Type_With_An_Unresolved_Base()
    {
        // The base type is from an assembly the file-set compilation does not
        // reference, so it arrives unresolved. csf cannot see whether M overrides
        // an external member — reordering it could desync an invisible family —
        // so it must leave M untouched.
        const string source
            = """
            class C : Some.External.Unreferenced.Base
            {
                public override void M(int zebra, int apple) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "M(int zebra, int apple)",
                output);
    }

    [Fact]
    public void Skips_A_Method_On_A_Type_With_An_Unresolved_Interface()
    {
        // The interface is from an unreferenced assembly, so it arrives
        // unresolved. M might implement an external interface member; csf cannot
        // see that family and must not reorder M.
        const string source
            = """
            class C : Some.External.IUnresolved
            {
                public void M(int zebra, int apple) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "M(int zebra, int apple)",
                output);
    }

    [Fact]
    public void Skips_A_Method_Overriding_An_External_Base()
    {
        // object.Equals lives in metadata — its family root is not in source.
        const string source
            = """class C { public override bool Equals(object x, object y) => false; }""";

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "Equals(object x, object y)",
                output);
    }

    // --- the safety gate ---------------------------------------------------------------
    [Fact]
    public void Skips_A_Method_Used_As_A_Method_Group_Delegate()
    {
        // F is converted to an Action — a method group. Reordering its declaration
        // would not be matched by the conversion, so F is left entirely untouched.
        const string source
            = """
            using System;
            class C
            {
                void F(int z, int a) { }
                Action<int, int> Hold() => F;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "void F(int z, int a)",
                output);
    }

    [Fact]
    public void Skips_An_Extension_Block_Method_Used_As_A_Static_Method_Group()
    {
        const string source
            = """
            using System;
            static class Exts
            {
                extension(int[] source)
                {
                    public int Pick(int zeta, int alpha) => source[zeta] - alpha;
                }
            }
            class C
            {
                Func<int[], int, int, int> pick = Exts.Pick;
            }
            """;

        AssertCompiles(
            source);

        Assert
            .Equal(
                source,
                RunSingle(
                    source));
    }

    [Fact]
    public void Skips_An_MSTest_DataRow_Method()
    {
        const string source
            = """
            class C
            {
                [Microsoft.VisualStudio.TestTools.UnitTesting.DataRow("x", "y")]
                public void T(string b, string a) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "T(string b, string a)",
                output);
    }

    [Fact]
    public void Skips_An_NUnit_TestCase_Method()
    {
        const string source
            = """
            class C
            {
                [NUnit.Framework.TestCase("x", "y")]
                public void T(string b, string a) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "T(string b, string a)",
                output);
    }

    [Fact]
    public void Skips_An_Operator_Method()
    {
        // An operator's parameter order is a positional contract.
        const string source
            = """
            class C
            {
                public static C operator +(C zeta, C alpha) => zeta;
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "operator +(C zeta, C alpha)",
                output);
    }

    [Fact]
    public void Skips_An_XUnit_Theory_With_InlineData()
    {
        // [InlineData] binds its literals to parameters BY POSITION; reordering the
        // declaration would feed each literal to the wrong parameter. The method is a
        // positional contract and must keep its original parameter order.
        const string source
            = """
            class C
            {
                [Xunit.Theory]
                [Xunit.InlineData("x", "y")]
                public void T(string b, string a) { }
            }
            """;

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "T(string b, string a)",
                output);
    }

    [Fact]
    public void Skips_Deconstruct()
    {
        const string source
            = """class C { public void Deconstruct(out int z, out int a) { z = 0; a = 0; } }""";

        var output
            = RunSingle(
                source);

        Assert
            .Contains(
                "Deconstruct(out int z, out int a)",
                output);
    }

    // --- harness -----------------------------------------------------------------------
    private static string RunSingle(
        string source)
    {
        var input
            = new[]
            {
                new WholeSetParameterReorder.FileText(
                    "a.cs",
                    source)
            };

        return WholeSetParameterReorder
            .Run(
                input)[0]
            .Source;
    }

    [Fact]
    public void The_Whole_Repo_Style_Set_Compiles_After_Reorder()
    {
        // A small multi-file program exercising several call-site forms together: the
        // result must compile with no errors after the whole-set reorder.
        const string fileA
            = """
            public class Calc
            {
                public Calc(int zeta, int alpha) { }
                public int Add(int zeta, int alpha) => zeta + alpha;
            }
            """;

        const string fileB
            = """
            class Program
            {
                static int Main()
                {
                    var calc = new Calc(1, 2);
                    return calc.Add(3, 4);
                }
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

    // --- signature-family consistency --------------------------------------------------
    [Fact]
    public void Virtual_And_Override_Get_The_Same_Permutation_Across_Files()
    {
        const string baseSource
            = """public class B { public virtual void F(int z, int a) { } }""";

        const string derivedSource
            = """public class D : B { public override void F(int beta, int alpha) { } }""";

        (
            string rewrittenBase,
            string rewrittenDerived)
            = RunTwo(
                baseSource,
                derivedSource);

        Assert
            .Matches(
                @"virtual void F\(int a,\s*int z\)",
                rewrittenBase);

        Assert
            .Matches(
                @"override void F\(int alpha,\s*int beta\)",
                rewrittenDerived);

        AssertCompiles(
            rewrittenBase,
            rewrittenDerived);
    }

    private static (string First, string Second) RunTwo(
        string first,
        string second)
    {
        var input
            = new[]
            {
                new WholeSetParameterReorder.FileText(
                    "first.cs",
                    first),
                new WholeSetParameterReorder.FileText(
                    "second.cs",
                    second),
            };

        var output
            = WholeSetParameterReorder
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
                    "WholeSetParameterReorderTests",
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
