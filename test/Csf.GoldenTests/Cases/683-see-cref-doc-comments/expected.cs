using System.Collections.Generic;

/// <summary>
/// A cache of <typeparamref name="TValue"/> keyed by <see cref="string"/>; see <see cref="Get(string)"/> and <seealso cref="List{T}"/>.
/// </summary>
/// <typeparam name="TValue">What is cached. Must not be <see langword="null"/>.</typeparam>
public class Cache<TValue>
{
    private readonly Dictionary<string, TValue> items
        = new();

    /// <inheritdoc cref="Get(string)"/>
    public TValue this[
        string key]
        => Get(
            key);

    /// <summary>Returns the value for <paramref name="key"/>, or throws <see cref="KeyNotFoundException"/>.</summary>
    /// <param name="key">The key; compare <see cref="Dictionary{TKey, TValue}.this[TKey]"/>.</param>
    /// <returns>The cached <typeparamref name="TValue"/>.</returns>
    /// <exception cref="KeyNotFoundException">Thrown when <paramref name="key"/> is absent.</exception>
    public TValue Get(
        string key)
    {
        return items[key];
    }
}
