public class Labels
{
    public void Label(
        object o,
        int stars)
    {
        switch (o)
        {
            case 1
                when stars > 0
                    && stars < 10:
            {
                break;
            }
            case 2
                or 3:
            {
                break;
            }
            case Order
                {
                    Id: 1,
                    Name: "x",
                }:
            {
                break;
            }
            case Order
                {
                    Id: 2,
                } order when order.Ok:
            {
                break;
            }
            case int i when i > 0:
            {
                break;
            }
            case int k
                when Check(
                    k):
            {
                break;
            }
            case [
                    1,
                    2,
                ]:
            {
                break;
            }
            default:
            {
                break;
            }
        }
    }
}
