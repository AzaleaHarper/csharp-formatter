namespace Foo;

public record Point(
    int X,
    int Y);

public class Shapes
{
    private readonly System.Func<object?>? _user;

    public bool AnyUser(
        System.Collections.Generic.List<object?> users)
        => users
            .Exists(
                user => Describe(
                    user) is not null);

    private static string? Describe(
        object? value)
        => value
            ?.ToString();

    public int Classify(
        (int, int)[] pairs,
        object value)
    {
        var (
            x,
            y)
            = pairs[0];

        foreach (var (left, right) in pairs)
        {
            x
                += left + right;
        }

        try
        {
            x++;
        }
        catch (System.InvalidOperationException)
        when (x > 0)
        {
            x--;
        }

        return value switch
        {
            Point { } when x > 0 => 1,
            _ => 0,
        };
    }

    public bool HasUser()
        => _user
            ?.Invoke() is not null;

    public bool IsEmpty(
        string? text)
        => text! is "";

    public bool IsPoint()
        => GetValue() is Point
        {
            X: > 0,
        };

    private static object? GetValue()
        => null;

    public int[] Numbers()
        => [
            1,
            2,
        ];
}
