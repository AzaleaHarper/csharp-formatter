public sealed class Receipt
{
    public string Text = "";
}

public class Till
{
    public string Ring(int code)
    {
        switch (code)
        {
            case 1:
                Receipt receipt = new Receipt();
                receipt.Text = "one";
                return receipt.Text;
            case 2:
                receipt = new Receipt();
                receipt.Text = "two";
                return receipt.Text;
            default:
                return "none";
        }
    }
}
