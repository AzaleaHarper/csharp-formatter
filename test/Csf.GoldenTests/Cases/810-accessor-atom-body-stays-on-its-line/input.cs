public class Settings
{
    private string _name;

    public string Name { get => _name; set => _name = value; }

    public int Count { get => _items.Count; }

    public string Label { get => _label ?? "none"; init => _label = value; }

    public bool Ready { get => _ready; private set => SetField(ref _ready, value); }

    public event EventHandler Changed { add => _changed += value; remove => _changed -= value; }

    public int this[int i] { get => _items[i]; }

    public string Fits { get => _aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa; }

    public string Wide { get => _bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb; }

    public int Commented { get /* why */ => _count; }

    public string Text { get => @"one
two"; }

    public string Display => _name;
}
