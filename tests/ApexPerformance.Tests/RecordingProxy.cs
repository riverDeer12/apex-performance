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

        return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
    }
}
