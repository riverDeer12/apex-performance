using System.Reflection;

namespace ApexPerformance.Tests;

/// <summary>
/// Fake of any interface for unit tests, without a mocking package: records the calls
/// and returns defaults, or throws <see cref="Throw"/> when it is set.
/// </summary>
public class RecordingProxy<T> : DispatchProxy where T : class
{
    public List<(string Method, object?[] Arguments)> Calls { get; } = [];

    public Exception? Throw { get; set; }

    public static (T Fake, RecordingProxy<T> Recorder) Create()
    {
        var fake = Create<T, RecordingProxy<T>>();
        return (fake, (RecordingProxy<T>)(object)fake);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        Calls.Add((targetMethod!.Name, args ?? []));

        if (Throw is not null)
            throw Throw;

        var returnType = targetMethod.ReturnType;

        if (returnType == typeof(void))
            return null;
        if (returnType == typeof(Task))
            return Task.CompletedTask;
        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            return FromResult(returnType.GetGenericArguments()[0]);

        return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
    }

    /// <summary>A finished task of the type's default: an empty list for a list, so awaiting callers go on.</summary>
    private static object FromResult(Type resultType)
    {
        var result = resultType.IsValueType ? Activator.CreateInstance(resultType)
            : resultType.IsGenericType && resultType.GetGenericTypeDefinition() == typeof(List<>)
                ? Activator.CreateInstance(resultType)
                : null;

        return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(resultType)
            .Invoke(null, [result])!;
    }
}
