namespace Foo;

public class Bar
{
    private void M(
        Bar data)
    {
        foreach (var id in data
            .Scopes
            .Select(
                x => x
                    .Id)
            .Union(
                data
                    .Resources
                    .Select(
                        x => x
                            .Id)))
        {
            N(
                id);
        }

        foreach (var scope in data
            .Scopes)
        {
            N(
                scope);
        }
    }
}
