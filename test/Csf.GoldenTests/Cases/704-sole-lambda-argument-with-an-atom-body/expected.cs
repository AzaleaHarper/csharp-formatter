using System.Linq;

public class Visitors
{
    public bool Any()
        => visitors
            .Any(v => v.HasTicket);

    public void Run()
    {
        items
            .Select(
                dbl);

        items
            .Where(p => p.IsActive);

        items
            .ForEach(
                x => Use(
                    x));

        var names
            = people
                .Where(p => p.IsActive)
                .Select(p => p.Name)
                .ToList();

        Register(x => x.Name);
    }

    public void Widths()
    {
        Register(x => x.NameThatRunsToTheWidthWithItsSemicolonXXXXXXXXXXXXXXXX);

        Register(
            x => x.NameThatRunsToTheWidthWithItsSemicolonXXXXXXXXXXXXXXXXX);

        services
            .AddSingleton<IVeryLongServiceInterfaceName>(
                serviceProvider => serviceProvider.GetRequiredService<VeryLongImplementationName>());

        Lazy<Clock> lazy
            = new(() => Clock.Default);
    }
}
