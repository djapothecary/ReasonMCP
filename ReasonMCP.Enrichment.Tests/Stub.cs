using System.Reflection;

namespace ReasonMCP.Enrichment.Tests;

/// <summary>
/// Implements an interface with chosen results per method. Other methods return an empty or default
/// result, and every call is recorded. Create one with <see cref="Of"/>.
/// </summary>
public class Stub<T> : DispatchProxy where T : class
{
    private readonly Dictionary<string, Func<object?[], object?>> _results = [];

    public List<(string Method, object?[] Arguments)> Calls { get; } = [];

    public static (T Object, Stub<T> Control) Of()
    {
        var proxy = Create<T, Stub<T>>();
        return (proxy, (Stub<T>)(object)proxy);
    }

    public Stub<T> Returns(string method, Func<object?[], object?> result)
    {
        _results[method] = result;
        return this;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? arguments)
    {
        Calls.Add((method!.Name, arguments ?? []));

        if (_results.TryGetValue(method.Name, out var result))
        {
            return result(arguments ?? []);
        }

        var type = method.ReturnType;
        if (type == typeof(Task))
        {
            return Task.CompletedTask;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var value = type.GetGenericArguments()[0];
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(value)
                .Invoke(null, [value.IsValueType ? Activator.CreateInstance(value) : null]);
        }

        return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }
}
