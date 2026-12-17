using System.Linq;

public class Initializers
{
    public object Query(
        object o,
        Order[] orders)
    {
        if (o
            == new Order
            {
                Id = 1
            })
        {
        }

        if (o is Order
            {
                Id: 1,
                Name: "x"
            } order
                && order
                    .Ok)
        {
        }

        var picked
            = orders
                .Where(
                    x => x
                        .Ok)
                .OrderByDescending(
                    x => x
                        .Id)
                .Select(
                    x => new
                    {
                        x.Id,
                        x.Name,
                    })
                .Select(
                    x => x
                        .Id);

        return orders
            .Select(
                x => new Order
                {
                    Id = x.Id
                })
            .First();
    }
}
