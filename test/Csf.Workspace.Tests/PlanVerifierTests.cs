using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class PlanVerifierTests
{
    [Fact]
    public void FamiliesIntroducingNewErrors_Attributes_An_Unimplemented_Interface_Member_To_Its_Family()
    {
        // The #272 verification hole: a plan that reorders an interface member but
        // not its implicit implementation introduces CS0535 — a diagnostic whose
        // location is the interface NAME in the class's base list, not a call site.
        // The verifier must trace that type-level diagnostic back to the planned
        // family (via the named type's members) and block it; before the fix it
        // detected the error but attributed it to no family, pruning nothing.
        //
        // The implementation is stranded via the corpus fusion shape: it implements a
        // member of TWO interfaces and the rewriter resolves it to the FIRST one
        // (INotificationSender), whose family is not in the plan — so the shadow
        // rewrite reorders ICustomerEmailSender's declaration but not the class.
        const string source
            = """
            public class Identity { }
            public interface INotificationSender
            {
                void SendNotification(Identity identity, string replacedEmail);
            }
            public interface ICustomerEmailSender
            {
                void SendNotification(Identity identity, string email);
            }
            public class CustomerEmailSender : INotificationSender, ICustomerEmailSender
            {
                public void SendNotification(Identity identity, string replacedEmail) { }
            }
            """;

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                source,
                                path: "/repo/Sender.cs")
                    ]);

        var interfaceMethod
            = cSharpCompilation
                .GetTypeByMetadataName(
                    "ICustomerEmailSender")!
                .GetMembers(
                    "SendNotification")
                .OfType<IMethodSymbol>()
                .Single();

        var familyKey
            = FamilyKey
                .Of(
                    interfaceMethod);

        // Reorder ONLY ICustomerEmailSender's family — the pre-fix planner's
        // broken output for the corpus shape.
        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey] =
                    [
                        1,
                        0
                    ],
                });

        var projectCompilation
            = ProjectCompilationFactory
                .Of(
                    cSharpCompilation,
                    "/repo/Sender.csproj",
                    new TargetFramework(
                        "net9.0"));

        var blockedFamilyKeys
            = PlanVerifier
                .FamiliesIntroducingNewErrors(
                    [
                        projectCompilation
                    ],
                    wholeSetReorderPlan);

        Assert
            .Contains(
                familyKey,
                blockedFamilyKeys);
    }

    [Fact]
    public void FamiliesIntroducingNewErrors_Blocks_A_Base_Reorder_That_Introduces_A_CS0109_On_A_New_Member()
    {
        // The corpus preview's empirical shape: reordering a BASE method under a
        // `new`-hiding subclass makes the derived `new` redundant — CS0109 on
        // the DERIVED declaration, whose own family is not in the plan. The
        // culprit base family is only reachable through the containing type's
        // inherited-members walk.
        const string source
            = """
            public class B { public void M(long size, int fd) { } }
            public class D : B { public new void M(long size, int fd) { } }
            """;

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                source,
                                path: "/repo/NewHiding.cs")
                    ]);

        var baseMethod
            = cSharpCompilation
                .GetTypeByMetadataName(
                    "B")!
                .GetMembers(
                    "M")
                .OfType<IMethodSymbol>()
                .Single();

        var familyKey
            = FamilyKey
                .Of(
                    baseMethod);

        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey] =
                    [
                        1,
                        0
                    ],
                });

        var blockedFamilyKeys
            = PlanVerifier
                .FamiliesIntroducingNewErrors(
                    [
                        ProjectCompilationFactory
                            .Of(
                                cSharpCompilation,
                                "/repo/NewHiding.csproj",
                                new TargetFramework(
                                    "net9.0"))
                    ],
                    wholeSetReorderPlan);

        Assert
            .Contains(
                familyKey,
                blockedFamilyKeys);
    }

    [Fact]
    public void FamiliesIntroducingNewErrors_Blocks_A_Regression_Whose_Error_Surfaces_In_A_Referrer_Project()
    {
        // #252: the verifier was per-compilation — each project's shadow kept
        // binding against its peers' PRE-reorder declarations (the in-set
        // CompilationReference snapshots), so a regression whose ERROR surfaces
        // in a referrer was invisible: App's method group `lib.M` matches
        // `Action<int, string>` against the original Lib but breaks (CS0123)
        // against the reordered one. App has no rewritten tree of its own, so
        // the old verifier skipped it outright. The shadow set must be chained
        // like the post-reorder fold (#288): every referrer re-pointed at its
        // peers' shadows and diffed even when its own trees are untouched.
        const string libSource
            = """
            public class Lib
            {
                public void M(int zebra, string apple) { }
            }
            """;

        const string appSource
            = """
            public class User
            {
                public System.Action<int, string> Wire(Lib lib) => lib.M;
            }
            """;

        var libCompilation
            = CSharpCompilation
                .Create(
                    "Lib",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                libSource,
                                path: "/repo/Lib.cs")
                    ],
                    FileSetCompilation
                        .Create(
                            [])
                        .References,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        var appCompilation
            = CSharpCompilation
                .Create(
                    "App",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                appSource,
                                path: "/repo/App.cs")
                    ],
                    FileSetCompilation
                        .Create(
                            [])
                        .References
                        .Append(
                            libCompilation
                                .ToMetadataReference()),
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        var libMethod
            = libCompilation
                .GetTypeByMetadataName(
                    "Lib")!
                .GetMembers(
                    "M")
                .OfType<IMethodSymbol>()
                .Single();

        var familyKey
            = FamilyKey
                .Of(
                    libMethod);

        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey] =
                    [
                        1,
                        0
                    ],
                });

        var blockedFamilyKeys
            = PlanVerifier
                .FamiliesIntroducingNewErrors(
                    [
                        ProjectCompilationFactory
                            .Of(
                                libCompilation,
                                "/repo/Lib.csproj",
                                new TargetFramework(
                                    "net9.0")),
                        ProjectCompilationFactory
                            .Of(
                                appCompilation,
                                "/repo/App.csproj",
                                new TargetFramework(
                                    "net9.0"))
                    ],
                    wholeSetReorderPlan);

        Assert
            .Contains(
                familyKey,
                blockedFamilyKeys);
    }

    [Fact]
    public void FamiliesIntroducingNewErrors_Blocks_A_Reorder_That_Introduces_A_CS0108_Hiding_Warning()
    {
        // #276: reordering D.M onto B.M's exact signature COMPILES — the only
        // compiler signal is the CS0108 hiding warning on D.M's declaration —
        // while existing d.M(...) call sites silently rebind from B.M to D.M.
        // The verifier must treat that warning as a regression and block the
        // family, attributing the declaration-located diagnostic to it.
        const string source
            = """
            public class B { public void M(int x, string y) { } }
            public class D : B { public void M(string z, int a) { } }
            """;

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                source,
                                path: "/repo/Hiding.cs")
                    ]);

        var derivedMethod
            = cSharpCompilation
                .GetTypeByMetadataName(
                    "D")!
                .GetMembers(
                    "M")
                .OfType<IMethodSymbol>()
                .Single();

        var familyKey
            = FamilyKey
                .Of(
                    derivedMethod);

        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey] =
                    [
                        1,
                        0
                    ],
                });

        var blockedFamilyKeys
            = PlanVerifier
                .FamiliesIntroducingNewErrors(
                    [
                        ProjectCompilationFactory
                            .Of(
                                cSharpCompilation,
                                "/repo/Hiding.csproj",
                                new TargetFramework(
                                    "net9.0"))
                    ],
                    wholeSetReorderPlan);

        Assert
            .Contains(
                familyKey,
                blockedFamilyKeys);
    }
}
