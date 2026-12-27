enum Kind
{
    Plain,
    Fancy
}

class Shelf
{
    int Size { get; set;
#if WIDE
        }

    int
#else
        }

    long
#endif
        Width;
}
