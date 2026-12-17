namespace Sample;

// A `using`, `lock` or `fixed` header is built from its parts: one holding a `{` (an
// interpolated string's, an initializer's) was cut at that brace, and the file was refused.
// An `await foreach` over a deconstruction keeps its `await`; it was dropped, and the file
// was refused.
public sealed class Headers
{
    public unsafe void Pin(
        string path)
    {
        fixed (char* start
            = Pick(
                $"{path}"))
        {
            Use(
                start);
        }
    }

    public async Task Run(
        string path)
    {
        using (var reader
            = Open(
                $"{path}.txt"))
        {
            Use(
                reader);
        }

        await using (var scope
            = Create(
                new Options
                {
                    Name = "x",
                }))
        {
            Use(
                scope);
        }

        using (Open(
            $"{path}.lock"))
        {
            Use(
                path);
        }

        lock (Gate(
            $"{path}"))
        {
            Use(
                path);
        }

        await foreach (var (key, value) in ReadAsync())
        {
            Use(
                key,
                value);
        }
    }
}
