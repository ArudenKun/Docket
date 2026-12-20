using System.Diagnostics.CodeAnalysis;
using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;

namespace Docket.Navigation;

public static class NavigationParameterExtensions
{
    extension(INavigationParameters? parameters)
    {
        public bool TryGet<T>([NotNullWhen(true)] out T? value)
            where T : class
        {
            if (
                parameters is not null
                && parameters.TryGetValue<T>(NavigationParameterKey<T>.Value, out var rawValue)
            )
            {
                value = rawValue;
                return true;
            }

            value = null;
            return false;
        }

        public T? GetOrNull<T>()
            where T : class => parameters.TryGet<T>(out var value) ? value : null;

        public T GetOrDefault<T>()
            where T : class, new() => parameters.GetOrNull<T>() ?? new T();

        public T Get<T>()
            where T : class
        {
            ArgumentNullException.ThrowIfNull(parameters);

            return parameters.TryGet<T>(out var value)
                ? value
                : throw new KeyNotFoundException($"No value found for {typeof(T).FullName}");
        }

        public INavigationParameters With(params INavigationParameters[] others)
        {
            ArgumentNullException.ThrowIfNull(others);

            var merged = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            if (parameters is not null)
            {
                CopyEntries(parameters, merged);
            }

            foreach (var other in others)
            {
                ArgumentNullException.ThrowIfNull(other);
                CopyEntries(other, merged);
            }

            return Create(merged);
        }

        public INavigationParameters With<T>(T value)
            where T : class
        {
            ArgumentNullException.ThrowIfNull(value);

            var merged = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            if (parameters is not null)
            {
                CopyEntries(parameters, merged);
            }

            merged[NavigationParameterKey<T>.Value] = value;

            return Create(merged);
        }
    }

    private static NavigationParameters Create(Dictionary<string, object> entries)
    {
        var result = new NavigationParameters();

        foreach (var (key, value) in entries)
        {
            result.Add(key, value);
        }

        return result;
    }

    private static void CopyEntries(
        INavigationParameters source,
        Dictionary<string, object> destination
    )
    {
        foreach (var (key, value) in source)
        {
            destination[key] = value;
        }
    }
}
