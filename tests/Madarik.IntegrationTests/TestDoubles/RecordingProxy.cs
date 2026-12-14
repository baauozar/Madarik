using System.Reflection;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// A stand-in for any interface: returns the default value for every call. For Mediator.ISender it records the requests sent,
/// and answers with what <c>respond</c> returns for a given request (null = the default value).
/// </summary>
public class RecordingProxy<T> : DispatchProxy where T : class
{
    private List<object> _sent = [];
    private Func<object, object?>? _respond;

    public static T Create(List<object>? sent = null, Func<object, object?>? respond = null)
    {
        var proxy = Create<T, RecordingProxy<T>>();
        var self = (RecordingProxy<T>)(object)proxy;
        self._sent = sent ?? [];
        self._respond = respond;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        object? response = null;
        if (typeof(T) == typeof(Mediator.ISender) && args is { Length: > 0 } && args[0] is not null)
        {
            _sent.Add(args[0]!);
            response = _respond?.Invoke(args[0]!);
        }

        var returnType = targetMethod!.ReturnType;
        if (returnType == typeof(Task))
            return Task.CompletedTask;
        if (returnType == typeof(ValueTask))
            return ValueTask.CompletedTask;
        if (response is not null && returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
            return Activator.CreateInstance(returnType, response);
        return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
    }
}
