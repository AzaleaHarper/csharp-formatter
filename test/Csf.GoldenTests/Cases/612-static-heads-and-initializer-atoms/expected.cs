namespace Foo;

public class Bar
{
    private void M(
        Bar w)
    {
        var r
            = Factory
                .Create(
                    1,
                    2,
                    Guid.NewGuid());

        Outer s
            = new()
            {
                X = 1,
                Name = w.Name,
                Stamp = Guid.NewGuid(),
                Inner
                    = new Inner
                    {
                        Y = 2
                    },
                Mode
                    = w
                        .Mode
                        ?? Fallback.Mode,
            };

        Console.WriteLine();
    }
}
