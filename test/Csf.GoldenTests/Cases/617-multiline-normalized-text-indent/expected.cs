namespace Foo;

public class Builders
{
    public int Kind(
        int key,
        System.Collections.Concurrent.ConcurrentDictionary<int, int> mappings)
    {
        return mappings
            .GetOrAdd(
                key,
                value => new Holder
                {
                    Label = @"first
second",
                    Value = value,
                }
                    .Value);
    }

    public object[] Wrap(
        object operation)
    {
        return Apply(
            item => new[]
            {
                item,
                operation,
            },
            operation);
    }

    private static object[] Apply(
        System.Func<object, object[]> make,
        object operation)
        => make(
            operation);

    private sealed class Holder
    {
        public string Label { get; set; }
            = "";

        public int Value { get; set; }
    }
}
