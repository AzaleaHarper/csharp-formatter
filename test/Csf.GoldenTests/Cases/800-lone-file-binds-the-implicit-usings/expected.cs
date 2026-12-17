// A file formatted outside any project binds against the BCL with the SDK's implicit usings
// as global usings (spec § 12), so a framework name resolves without a `using` and a chain
// on a framework value chops as it does in the project (`Console.Out` / `.WriteLine(`,
// `DateTime.UtcNow` / `.Ticks`); a type of the file's own still binds, and a name that binds
// to nothing is read by its casing (spec § 4).
public class Lone
{
    public void Run(
        string name,
        List<int> items)
    {
        Console.Out
            .WriteLine(
                name);

        var ticks
            = DateTime.UtcNow
                .Ticks;

        var first
            = items.FirstOrDefault();

        var path
            = Path.Combine(
                name,
                "x");

        var tasks
            = Task.WhenAll(
                Task.CompletedTask);

        var fromTheProject
            = Registry.Current.Count;

        Console.WriteLine(
            ticks
                + first
                + path.Length
                + fromTheProject);
    }
}
