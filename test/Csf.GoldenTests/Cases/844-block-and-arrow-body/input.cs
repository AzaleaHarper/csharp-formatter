class Square
{
    double Side { get; set; }
#if WIDE
    double Area()
#endif
        => Side * Side;
    int this[int i] { get { return i; } => i; } => i;
    int Count() { return 1; } => 2;
}
