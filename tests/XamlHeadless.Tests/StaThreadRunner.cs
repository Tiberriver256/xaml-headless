using System.Collections.Concurrent;
using Xunit;

namespace XamlHeadless.Tests;

/// <summary>
/// Dedicated single-thread STA executor so WPF-NT tests share one Dispatcher affinity cleanly across xUnit tests.
/// </summary>
internal static class StaThreadRunner
{
    private static readonly BlockingCollection<Action> Queue = [];
    private static readonly Thread Worker;

    static StaThreadRunner()
    {
        Worker = new Thread(() =>
        {
            foreach (var work in Queue.GetConsumingEnumerable())
                work();
        })
        {
            IsBackground = true,
            Name = "XamlHeadless.Wpf.TestSta"
        };
        if (OperatingSystem.IsWindows())
            Worker.SetApartmentState(ApartmentState.STA);
        Worker.Start();
    }

    public static T Run<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue.Add(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task.GetAwaiter().GetResult();
    }

    public static void Run(Action action) => Run(() => { action(); return 0; });
}

[CollectionDefinition("HeadlessSerial", DisableParallelization = true)]
public sealed class HeadlessSerialCollection { }
