namespace Foo;

public class Bar
{
    private static Bar Complex { get; }
        = Factory.Create(
            Helper.RandomEmail(),
            new Item(
                1),
            [
                2
            ]);

    private static Bar Simple { get; }
        = Factory.Create(1, 2, Guid.NewGuid());

    private void M()
    {
        var r
            = Factory.Create(
                Helper.RandomEmail(),
                new Item(
                    1),
                [
                    2
                ]);
    }
}
