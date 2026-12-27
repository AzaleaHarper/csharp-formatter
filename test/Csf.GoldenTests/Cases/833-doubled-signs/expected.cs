namespace Library;

public class Signs
{
    public int Add(
        int a,
        int b)
        => a + +b
        - -a;

    public int AlsoSame(
        int a)
        => + +a;

    public int Down(
        ref int a)
        => - --a;

    public bool Not(
        bool a)
        => !!a;

    public int Same(
        int a)
        => - -a;

    public unsafe int Seen(
        int a)
        => *&a;
}
