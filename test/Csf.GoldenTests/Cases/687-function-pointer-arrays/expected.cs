// An array whose element type is a function pointer stays tight before its rank, like
// `new int[2]`; so do a pointer to a function pointer and a `sizeof` of one.
internal static unsafe class Table
{
    public static int Use()
    {
        var table
            = new delegate*<int, int>[2];

        var typed
            = new delegate* managed<int, int>[3];

        var unmanaged
            = new delegate* unmanaged<int, void>[2][];

        var nested
            = new delegate*<int, int>*[2];

        var pointer
            = (delegate*<int, int>*)null;

        var size
            = sizeof(delegate*<int, int>);

        return table
            .Length
            + typed
                .Length
            + unmanaged
                .Length
            + nested
                .Length
            + size;
    }
}
