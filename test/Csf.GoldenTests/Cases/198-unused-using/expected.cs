global using System;
using System.Collections.Generic;
using System.Linq;

public class C
{
    public int Sum(
        List<int> xs)
        => xs
            .Where(
                x => x > 0)
            .Sum();
}
