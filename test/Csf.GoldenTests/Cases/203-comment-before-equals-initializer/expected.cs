public class C
{
    public void M()
    {
        var invalidLocale
            // Simulates either an undefined or new enum value
            = (Locale)255;

        System
            .Console
            .WriteLine(
                invalidLocale);
    }
}
