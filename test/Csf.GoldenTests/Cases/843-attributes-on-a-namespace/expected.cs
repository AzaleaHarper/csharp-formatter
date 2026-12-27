[assembly: First]

[module
#if WIDE
    : First,
    Second
#endif
    ("A")] // both
namespace Library;

internal class Shelf { }
