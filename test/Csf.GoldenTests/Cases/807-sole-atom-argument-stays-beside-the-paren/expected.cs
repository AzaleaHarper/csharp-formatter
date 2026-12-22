public class Orders
    : Base
{
    public Orders()
        : this(DefaultCapacity) { }

    public Orders(
        int capacity)
        : base(capacity) { }

    public void Atoms(
        Order order,
        string text,
        int count)
    {
        Directory.CreateDirectory(_root);

        Console.WriteLine(text);

        Use(order.Id);

        Use(Load());

        Use(-count);

        Use(nameof(order));

        Use(typeof(Order));

        Use(default);

        Use([]);

        Use($"total {count}");

        Use(_items[0]);

        Use(ref count);

        Parse(
            text,
            out var parsed);

        Try(out var result);

        ManualResetEventSlim gate
            = new(initialState: false);

        throw new ArgumentNullException(nameof(order));
    }

    public void Escapes(
        int count)
    {
        Use("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx");

        Use(
            "yyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyy");

        Use(
            "a string literal long enough to carry this call line past eighty columns");

        Use(
            count /* why */);

        Use(
            @"one
two");

        Use(
            count + 1);

        Use(
            Make(count));

        Use(x => x.Id);
    }

    public string Name()
        => Describe(_name);
}
