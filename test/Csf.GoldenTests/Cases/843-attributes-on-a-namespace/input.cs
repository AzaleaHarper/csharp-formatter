[assembly: First]
[module
#if WIDE
: First, Second
#endif
("A")] // both
namespace Library;
class Shelf{ }
