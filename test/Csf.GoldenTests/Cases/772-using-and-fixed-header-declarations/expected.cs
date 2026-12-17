// A `using (...)` or `fixed (...)` header's declaration follows the `for` rule (spec § 3,
// exception 5): a value written whole stays beside `=`, any other splits at `=` as a
// declaration's does, and a header of several declarators chops after the parenthesis as a
// `for` clause does. A `using var` declaration takes the same shape; a `using (expression)`
// lays its expression out as any header does.
public unsafe class Resources
{
    public async Task Run(
        string s,
        byte[] array,
        IDisposable gate)
    {
        using (var r = Open())
        {
        }

        using (var r
            = Open(
                s,
                1))
        {
        }

        using (var r = s.Open)
        {
        }

        using (var r = s.Open())
        {
        }

        await using (var scope
            = Create(
                new Options
                {
                    Name = "x",
                }))
        {
        }

        using (
            var a = Open(),
            b
                = Open(
                    s,
                    1))
        {
        }

        using (gate)
        {
        }

        using (Open(
            s,
            1))
        {
        }

        using var stream = Stream;

        using var reader
            = Open(
                s,
                1);

        using var count = n - 1;

        await using var conn
            = Connect(
                s);

        fixed (byte* p = array)
        {
        }

        fixed (byte* p = &array[0])
        {
        }

        fixed (char* p
            = GetString(
                s))
        {
        }

        fixed (
            byte* p = array,
            q
                = Other(
                    s))
        {
        }
    }
}
