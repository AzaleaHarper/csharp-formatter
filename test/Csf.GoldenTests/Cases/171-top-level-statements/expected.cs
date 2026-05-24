using System;

Greeter greeter
    = new();

greeter
    .Greet();

foreach (var name in args)
{
    greeter
        .Greet();
}

return 0;

internal class Greeter
{
    public void Greet() { }
}
