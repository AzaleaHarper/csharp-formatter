using System;

static class Native
{
    private static ReadOnlySpan<byte> Prefix => "GET "u8;
    public static nint Add(nint a, nuint b){ nint size = (nint)b; return a+size; }
    public static bool Matches(ReadOnlySpan<byte> line) => line.StartsWith("GET "u8) || line.StartsWith("HEAD"u8) || line.SequenceEqual(Prefix);
    public static void Use()
    {
        nint pointerSized = nint.MaxValue; nuint unsigned = 1; var raw = """
            raw text
            """u8;
        Console.WriteLine(Add(pointerSized, unsigned) + raw.Length);
    }
}
