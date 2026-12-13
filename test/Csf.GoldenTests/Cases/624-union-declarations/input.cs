using System;
using System.Collections.Generic;

namespace Foo;

public record Dog(string Name);
public record Cat(string Name);
public union Pet(Dog, Cat);
union Bare(int, string);
/// <summary>Success or the failure that replaced it.</summary>
[Serializable]
public union Result<TValue>(TValue, Exception) where TValue : notnull
{
    public TValue ValueOr(TValue fallback) => this is TValue value ? value : fallback;
    public bool Failed => this is Exception;
    static int created, inspected;
    static public int Created => created + inspected;
}
public partial union Wide<TKey, TValue>(Dictionary<TKey, TValue>, List<KeyValuePair<TKey, TValue>>, TKey) where TKey : notnull where TValue : class { }
public union Annotated(Dog, Cat)
{
    // members come later
}

public class Shelter
{
    union Slot(Pet, int);
    public union Outcome(Pet, Exception) { public bool Adopted => this is Pet; }
    private readonly List<Pet> _pets = [];

    public Outcome Adopt(string name, bool feline)
    {
        Pet pet = feline ? new Cat(name) : new Dog(name);
        _pets.Add(pet);
        Slot slot = _pets.Count;
        return slot is int ? pet : new InvalidOperationException(name);
    }

    public string Describe(Pet pet) => pet switch
    {
        Dog dog => dog.Name,
        Cat cat => cat.Name,
    };
}
