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
        // The implementation is stranded via the id fusion shape: it implements a
        // member of TWO interfaces and the rewriter resolves it to the FIRST one
        // (INotificationSender), whose family is not in the plan — so the shadow
        // rewrite reorders ISampleEmailSender's declaration but not the class.
        const string source
            = """
            public class Identity { }
            public interface INotificationSender
            {
                void SendNotification(Identity identity, string replacedEmail);
            }
            public interface ISampleEmailSender
            {
                void SendNotification(Identity identity, string email);
            }
            public class SampleEmailSender : INotificationSender, ISampleEmailSender
            {
                public void SendNotification(Identity identity, string replacedEmail) { }
            }
            """;

        var cSharpCompilation
            = FileSetCompilation.Create(
                [
                    CSharpSyntaxTree.ParseText(
                        source,
                        path: "/repo/Sender.cs")
                ]);

        var interfaceMethod
            = cSharpCompilation
                .GetTypeByMetadataName(
                    "ISampleEmailSender")!
                .GetMembers(
                    "SendNotification")
                .OfType<IMethodSymbol>()
                .Single();

        var familyKey
            = FamilyKey.Of(
                interfaceMethod);

        // Reorder ONLY ISampleEmailSender's family — the pre-fix planner's
        // broken output for the id shape.
        WholeSetReorderPlan wholeSetReorderPlan
            = new(
                new Dictionary<string, int[]>(
                    StringComparer.Ordinal)
                {
                    [familyKey] = [
                        1,
                        0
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
                    projectCompilation
                ],
                wholeSetReorderPlan);

        Assert.Contains(
            familyKey,
            blockedFamilyKeys);
    }
}
