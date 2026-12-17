using System;

public class Arms
{
    public object Result(
        int stars,
        object o,
        object x,
        object y)
    {
        return stars switch
        {
            1 => Make(
                "poor",
                1),
            10 => (
                1,
                2),
            11 => Log(
                Make(
                    1),
                2),
            3 => a
                .b
                .c,
            4 => Factory.Create(
                1),
            5 => x ?? y,
            8 => new Order
            {
                Id = 1,
            },
            9
                =>
                [
                    1,
                    2,
                ],
            _ => Guid.NewGuid(),
        };
    }

    public string When(
        object o)
    {
        return o switch
        {
            int i
                when i > 0
                    && i < 10
                => "small",
            int j when j > 0 => "positive",
            int k
                when Check(
                    k)
                => "checked",
            int m when ready => "ready",
            int n when n.IsEven => "even",
            string s when s.Length > 0 => s,
            _ => "other",
        };
    }
}
