public class Animal
{
    public virtual string Describe()
    {
        return "animal";
    }

    public string Greet()
    {
        return "hi";
    }
}

public class Dog
    : Animal
{
    public override string Describe()
    {
        return base
            .Describe();
    }

    public string Speak()
    {
        return Greet()
            + base
                .Describe();
    }
}
