namespace Docket.Navigation;

public static class NavigationParameterKey<T>
{
    public static string Value { get; } =
        $"{typeof(T).FullName}, {typeof(T).Assembly.GetName().Name}";
}
