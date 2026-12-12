namespace N;

public enum Single
{
    Only,
}

public enum WithValue
{
    Only = 1,
}

[System.Flags]
public enum Commented
{
    Only, // the one value
}

public class Holder
{
    public enum Inner
    {
        One,
    }
}
