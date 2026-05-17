public class C
{
    [Obsolete] // attribute end-of-line comment
    public void M() { }

    [Theory]
    [InlineData(
        "42")] // LiteralExpressionSyntax
    [InlineData(
        "foo")] // IdentifierNameSyntax
    public void N(
        string s) { }
}
