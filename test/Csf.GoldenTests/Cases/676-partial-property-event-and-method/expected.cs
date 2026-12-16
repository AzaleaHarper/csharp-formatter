using System;

partial class Widget
{
    public partial int Count { get; }

    public partial string Name { get; set; }

    public partial event EventHandler? Changed;

    public partial int Measure(
        int scale);

    partial void OnChanged(
        string name);
}

partial class Widget
{
    private EventHandler? changed;

    private string name
        = "";

    public partial int Count
        => name
            .Length;

    public partial string Name
    {
        get
            => name;
        set
        {
            name
                = value;

            OnChanged(
                value);
        }
    }

    public partial event EventHandler? Changed
    {
        add
            => changed += value;
        remove
            => changed -= value;
    }

    public partial int Measure(
        int scale)
        => Count * scale;

    partial void OnChanged(
        string name)
    {
        changed
            ?.Invoke(
                this,
                EventArgs.Empty);
    }
}
