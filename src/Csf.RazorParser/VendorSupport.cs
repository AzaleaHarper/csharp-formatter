// What the copied parser reaches for and csf does not copy: a pool that Roslyn implements
// with internal types, and the tag helper binding results the syntax tree can carry, which a
// parse without the project never makes.
#nullable enable
using System.Collections.Concurrent;

namespace Microsoft.AspNetCore.Razor.PooledObjects
{
    internal abstract class ObjectPool<T>
        where T : class
    {
        public abstract T Get();

        public abstract void Return(
            T obj);
    }

    internal interface IPooledObjectPolicy<T>
        where T : class
    {
        T Create();

        bool Return(
            T obj);
    }

    internal class DefaultObjectPool<T>(
        IPooledObjectPolicy<T> policy,
        int maximumRetained)
        : ObjectPool<T>
        where T : class
    {
        private readonly ConcurrentBag<T> _items
            = [];

        public override T Get()
            => _items.TryTake(out var item)
            ? item
            : policy.Create();

        public override void Return(
            T obj)
        {
            if (policy.Return(obj)
                && _items.Count < maximumRetained)
            {
                _items.Add(obj);
            }
        }
    }
}

namespace Microsoft.AspNetCore.Razor.Language
{
    internal sealed record TagHelperInfo;

    internal sealed record TagHelperAttributeInfo;

    internal static class RazorFileKindExtensions
    {
        public static bool IsComponent(
            this RazorFileKind kind)
            => kind is RazorFileKind.Component or RazorFileKind.ComponentImport;
    }
}
