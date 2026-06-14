public class Widget
{
    public Widget Next;
}

public class C
{
    public void M(Widget[] items)
    {
        for (int i = 0; i < items.Length; i++)
        {
            Widget next;
            for (Widget widget = items[i]; widget != null; widget = next)
            {
                next = widget.Next;
            }
        }
    }
}
