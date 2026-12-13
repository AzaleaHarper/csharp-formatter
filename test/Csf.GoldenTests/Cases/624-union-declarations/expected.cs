using System;
using System.Collections.Generic;

namespace Foo;

public record Dog(
    string Name);

public record Cat(
    string Name);

public union Pet(
    Dog,
    Cat);

internal union Bare(
    int,
    string);

/// <summary>Success or the failure that replaced it.</summary>
[Serializable]
public union Result<TValue>(
    TValue,
    Exception)
    where TValue : notnull
{
    private static int created;

    private static int inspected;

    public static int Created
        => created + inspected;

    public bool Failed
        => this is Exception;

    public TValue ValueOr(
        TValue fallback)
        => this is TValue value
            ? value
            : fallback;
}

public partial union Wide<TKey, TValue>(
    Dictionary<TKey, TValue>,
    List<KeyValuePair<TKey, TValue>>,
    TKey)
    where TKey : notnull
    where TValue : class { }

public union Annotated(
    Dog,
    Cat)
{
    // members come later
}

public class Shelter
{
    private readonly List<Pet> _pets
        = [];

    public Outcome Adopt(
        bool feline,
        string name)
    {
        Pet pet
            = feline
                ? new Cat(
                    name)
                : new Dog(
                    name);

        _pets
            .Add(
                pet);

        Slot slot
            = _pets
                .Count;

        return slot is int
            ? pet
            : new InvalidOperationException(
                name);
    }

    public string Describe(
        Pet pet)
        => pet switch
        {
            Dog dog =>
                dog
                    .Name,
            Cat cat =>
                cat
                    .Name,
        };

    public union Outcome(
        Pet,
        Exception)
    {
        public bool Adopted
            => this is Pet;
    }

    internal union Slot(
        Pet,
        int);
}
