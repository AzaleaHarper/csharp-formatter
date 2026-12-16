using System;

partial class Widget
{
    public partial string Name { get; set; } public partial int Count { get; }
    public partial event EventHandler? Changed;
    partial void OnChanged(string name);
    public partial int Measure(int scale);
}

partial class Widget
{
    private string name = ""; private EventHandler? changed;
    public partial string Name { get => name; set { name = value; OnChanged(value); } }
    public partial int Count => name.Length;
    public partial event EventHandler? Changed { add => changed += value; remove => changed -= value; }
    partial void OnChanged(string name) { changed?.Invoke(this, EventArgs.Empty); }
    public partial int Measure(int scale) => Count*scale;
}
