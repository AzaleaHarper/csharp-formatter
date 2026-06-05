public class C
{
    public string Key { get; }
        = "k";

    public string Val { get; }
        = "v";

    public string Json { get; }
        = @$"""{nameof(Key)}"":{nameof(Val)},";
}
