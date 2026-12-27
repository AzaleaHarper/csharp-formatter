using System;

[Serializable,
#if WIDE
    Obsolete(
#else
    CLSCompliant(
#endif
        true)]
public class Shelf { }
