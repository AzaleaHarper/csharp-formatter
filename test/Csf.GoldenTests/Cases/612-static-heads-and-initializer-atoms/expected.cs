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
                Inner
                    = new Inner
                    {
                        Y = 2
                    },
                Mode
                    = w
                        .Mode
                        ?? Fallback.Mode,
                Name = w.Name,
                Stamp = Guid.NewGuid(),
                X = 1,
            };

        Console.WriteLine();
    }
}
