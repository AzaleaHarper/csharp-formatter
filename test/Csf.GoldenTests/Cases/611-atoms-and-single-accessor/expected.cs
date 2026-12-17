namespace Foo;

[Collection("ActiveWorkspace")]
[Route(
    "api/things",
    Name = "Things")]
public class Bar
{
    private void M(
        Bar destination,
        Bar scope)
    {
        Map(
            destination
                .Scopes,
            scope
                .Selected,
            nameof(destination));

        Deep(
            destination
                .Inner
                .Scopes);

        throw new ArgumentException(
            "bad",
            nameof(scope));
    }
}
