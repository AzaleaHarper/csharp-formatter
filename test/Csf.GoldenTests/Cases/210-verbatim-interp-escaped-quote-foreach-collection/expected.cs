public class C
{
    public void M()
    {
        foreach (var ch in @$"""{nameof(M)}"":{nameof(C)},")
        {
            System
                .Console
                .Write(
                    ch);
        }
    }
}
