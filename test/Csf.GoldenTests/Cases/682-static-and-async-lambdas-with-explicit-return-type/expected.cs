using System;
using System.Threading.Tasks;

internal static class Lambdas
{
    public static void Use()
    {
        Func<int, int> twice
            = static x => x * 2;

        Func<int, int, int> add
            = static (a, b) => a + b;

        var typed
            = int (string s) => s
                .Length;

        var nullable
            = string? (bool flag) => flag
                ? "yes"
                : null;

        Func<int, Task<int>> fetch
            = async (int id) =>
                {
                    await Task
                        .Delay(
                            id);

                    return id;
                };

        var staticTyped
            = static Task<string> (int id) => Task
                .FromResult(
                    id
                        .ToString());

        Func<Task> fire
            = static async () => await Task.Yield();

        Console
            .WriteLine(
                twice(
                    1)
                    + add(
                        1,
                        2)
                    + typed(
                        "x")
                    + nullable(
                        true)
                    + fetch(
                        1)
                        .Result
                    + staticTyped(
                        2)
                        .Result
                    + fire()
                        .IsCompleted);
    }
}
