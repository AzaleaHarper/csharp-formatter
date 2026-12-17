using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class CSharpVersionTests
{
    [Theory]
    [InlineData(
        9,
        LanguageFeature.NotPattern,
        true)]
    [InlineData(
        8,
        LanguageFeature.NotPattern,
        false)]
    [InlineData(
        10,
        LanguageFeature.FileScopedNamespaces,
        true)]
    [InlineData(
        9,
        LanguageFeature.FileScopedNamespaces,
        false)]
    [InlineData(
        11,
        LanguageFeature.RawStringLiterals,
        true)]
    [InlineData(
        10,
        LanguageFeature.RawStringLiterals,
        false)]
    [InlineData(
        8,
        LanguageFeature.SwitchExpression,
        true)]
    [InlineData(
        7,
        LanguageFeature.SwitchExpression,
        false)]
    [InlineData(
        11,
        LanguageFeature.NewlinesInInterpolations,
        true)]
    [InlineData(
        10,
        LanguageFeature.NewlinesInInterpolations,
        false)]
    [InlineData(
        8,
        LanguageFeature.TargetTypedDefault,
        true)]
    [InlineData(
        7,
        LanguageFeature.TargetTypedDefault,
        false)]
    [InlineData(
        9,
        LanguageFeature.TargetTypedNew,
        true)]
    [InlineData(
        8,
        LanguageFeature.TargetTypedNew,
        false)]
    [InlineData(
        9,
        LanguageFeature.TypePattern,
        true)]
    [InlineData(
        8,
        LanguageFeature.TypePattern,
        false)]
    public void Allows_A_Feature_Only_When_The_Major_Meets_Its_Minimum(
        int major,
        LanguageFeature feature,
        bool expected)
        => Assert.Equal(
            expected,
            new CSharpVersion(
                major)
                .Allows(
                    feature));

    [Fact]
    public void Every_Feature_Has_A_Minimum_Version()
    {
        // Guards the throwing default arm: a LanguageFeature added without a mapping
        // surfaces here in CI rather than at format time.
        foreach (var feature in Enum.GetValues<LanguageFeature>())
        {
            _
                = new CSharpVersion(
                    99)
                    .Allows(
                        feature);
        }
    }
}
