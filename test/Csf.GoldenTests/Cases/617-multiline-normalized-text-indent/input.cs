namespace Foo;

public class Builders
{
    public object[] Wrap(object operation)
    {
        return Apply(
            item => new[]
            {
                item,
                operation,
            },
            operation);
    }

    public int Kind(System.Collections.Concurrent.ConcurrentDictionary<int, int> mappings, int key)
    {
        return mappings.GetOrAdd(key, value => new Holder { Value = value, Label = @"first
second" }.Value);
    }

    private static object[] Apply(System.Func<object, object[]> make, object operation) => make(operation);

    private sealed class Holder
    {
        public int Value { get; set; }

        public string Label { get; set; } = "";
    }
}
