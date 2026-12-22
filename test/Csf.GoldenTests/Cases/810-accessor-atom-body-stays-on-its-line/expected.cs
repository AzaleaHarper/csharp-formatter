public class Settings
{
    private string _name;

    public int this[
        int i]
    {
        get => _items[i];
    }

    public int Commented
    {
        get
            /* why */
            => _count;
    }

    public int Count
    {
        get => _items.Count;
    }

    public string Display
        => _name;

    public string Fits
    {
        get => _aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa;
    }

    public string Label
    {
        get => _label ?? "none";
        init => _label = value;
    }

    public string Name
    {
        get => _name;
        set => _name = value;
    }

    public bool Ready
    {
        get => _ready;
        private set
            => SetField(
                ref _ready,
                value);
    }

    public string Text
    {
        get
            => @"one
two";
    }

    public string Wide
    {
        get
            => _bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb;
    }

    public event EventHandler Changed
    {
        add => _changed += value;
        remove => _changed -= value;
    }
}
