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
        // A plan that reorders an interface member but not its implicit implementation introduces
        // CS0535, located at the interface name in the class's base list, not at a call site. The
        // verifier must trace that type-level diagnostic back to the planned family through the
        // named type's members and block it.
        //
        // The implementation is stranded by fusion: it implements a member of two interfaces and
        // the rewriter resolves it to the first (INotificationSender), whose family is not in the
        // plan, so the shadow rewrite reorders ICustomerEmailSender's declaration but not the
        // class.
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
            = FileSetCompilation.Create(
                [
                    CSharpSyntaxTree.ParseText(
                        source,
                        path: "/repo/Sender.cs"),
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
            = FamilyKey.Of(
                interfaceMethod);

        // Reorder only ICustomerEmailSender's family: the broken plan the verifier must catch.
        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey]
                        =
                        [
                            1,
                            0,
                        ],
                });

        var projectCompilation
            = ProjectCompilationFactory.Of(
                cSharpCompilation,
                "/repo/Sender.csproj",
                new TargetFramework(
                    "net9.0"));

        var blockedFamilyKeys
            = PlanVerifier.FamiliesIntroducingNewErrors(
                [
                    projectCompilation,
                ],
                wholeSetReorderPlan);

        Assert.Contains(
            familyKey,
            blockedFamilyKeys);
    }

    [Fact]
    public void FamiliesIntroducingNewErrors_Blocks_A_Base_Reorder_That_Introduces_A_CS0109_On_A_New_Member()
    {
        // Reordering a base method under a `new`-hiding subclass makes the derived `new` redundant:
        // CS0109 on the derived declaration, whose own family is not in the plan. The culprit base
        // family is reachable only through the containing type's inherited members.
        const string source
            = """
            public class B { public void M(long size, int fd) { } }
            public class D : B { public new void M(long size, int fd) { } }
            """;

        var cSharpCompilation
            = FileSetCompilation.Create(
                [
                    CSharpSyntaxTree.ParseText(
                        source,
                        path: "/repo/NewHiding.cs"),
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
            = FamilyKey.Of(
                baseMethod);

        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey]
                        =
                        [
                            1,
                            0,
                        ],
                });

        var blockedFamilyKeys
            = PlanVerifier.FamiliesIntroducingNewErrors(
                [
                    ProjectCompilationFactory.Of(
                        cSharpCompilation,
                        "/repo/NewHiding.csproj",
                        new TargetFramework(
                            "net9.0")),
                ],
                wholeSetReorderPlan);

        Assert.Contains(
            familyKey,
            blockedFamilyKeys);
    }

    [Fact]
    public void FamiliesIntroducingNewErrors_Blocks_A_Regression_Whose_Error_Surfaces_In_A_Referrer_Project()
    {
        // A regression whose error surfaces in a referrer: App's method group `lib.M` matches
        // `Action<int, string>` against the original Lib but not the reordered one (CS0123), and
        // App has no rewritten tree of its own. The shadow set must be chained like the
        // post-reorder fold: every referrer re-pointed at its peers' shadows and diffed even when
        // its own trees are untouched.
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
            = CSharpCompilation.Create(
                "Lib",
                [
                    CSharpSyntaxTree.ParseText(
                        libSource,
                        path: "/repo/Lib.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var appCompilation
            = CSharpCompilation.Create(
                "App",
                [
                    CSharpSyntaxTree.ParseText(
                        appSource,
                        path: "/repo/App.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References
                    .Append(
                        libCompilation.ToMetadataReference()),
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
            = FamilyKey.Of(
                libMethod);

        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey]
                        =
                        [
                            1,
                            0,
                        ],
                });

        var blockedFamilyKeys
            = PlanVerifier.FamiliesIntroducingNewErrors(
                [
                    ProjectCompilationFactory.Of(
                        libCompilation,
                        "/repo/Lib.csproj",
                        new TargetFramework(
                            "net9.0")),
                    ProjectCompilationFactory.Of(
                        appCompilation,
                        "/repo/App.csproj",
                        new TargetFramework(
                            "net9.0")),
                ],
                wholeSetReorderPlan);

        Assert.Contains(
            familyKey,
            blockedFamilyKeys);
    }

    [Fact]
    public void FamiliesIntroducingNewErrors_Blocks_A_Reorder_That_Introduces_A_CS0108_Hiding_Warning()
    {
        // Reordering D.M onto B.M's exact signature compiles; the only compiler signal is the
        // CS0108 hiding warning on D.M, while existing d.M(...) calls silently rebind from B.M to
        // D.M. The verifier must treat that warning as a regression and attribute it to the family.
        const string source
            = """
            public class B { public void M(int x, string y) { } }
            public class D : B { public void M(string z, int a) { } }
            """;

        var cSharpCompilation
            = FileSetCompilation.Create(
                [
                    CSharpSyntaxTree.ParseText(
                        source,
                        path: "/repo/Hiding.cs"),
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
            = FamilyKey.Of(
                derivedMethod);

        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey]
                        =
                        [
                            1,
                            0,
                        ],
                });

        var blockedFamilyKeys
            = PlanVerifier.FamiliesIntroducingNewErrors(
                [
                    ProjectCompilationFactory.Of(
                        cSharpCompilation,
                        "/repo/Hiding.csproj",
                        new TargetFramework(
                            "net9.0")),
                ],
                wholeSetReorderPlan);

        Assert.Contains(
            familyKey,
            blockedFamilyKeys);
    }
}
