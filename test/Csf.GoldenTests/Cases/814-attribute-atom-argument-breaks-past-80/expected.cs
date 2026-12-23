using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Goldens.Attributes.Tests.ForTheStoresAndADepot")]
[assembly: InternalsVisibleTo(
    "Goldens.Attributes.Tests.ForTheStoresAndADepots")]

namespace Goldens.Attributes;

public static class Messages
{
    public const string TheOrderWasNotFoundInTheStoreOrInTheWarehousesOnTime
        = "a";

    public const string TheOrderWasNotFoundInTheStoreTodaysOnTime
        = "d";

    public const string TheOrderWasNotFoundInTheStoresOrInTheWarehousesOnTime
        = "b";

    public const string TheOrdersWereNotFoundInTheStoreTodayOnTime
        = "c";
}

// A single atom argument stays beside `(` while its line fits in 80
// columns; at 81 it takes a line of its own, as any other argument does.
public class Order
{
    [Description(Messages.TheOrderWasNotFoundInTheStoreOrInTheWarehousesOnTime)]
    public int Atom { get; init; }

    [Description(
        Messages.TheOrderWasNotFoundInTheStoresOrInTheWarehousesOnTime)]
    public int AtomPast { get; init; }

    [Display(Name = nameof(Messages.TheOrderWasNotFoundInTheStoreTodaysOnTime))]
    public int Named { get; init; }

    [Display(
        Name = nameof(Messages.TheOrdersWereNotFoundInTheStoreTodayOnTime))]
    public int NamedPast { get; init; }
}
