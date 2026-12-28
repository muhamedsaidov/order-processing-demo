using System.Diagnostics;

namespace IntegrationTests;

public static class Eventually
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Repeats the check until it returns a value. Used instead of fixed delays.</summary>
    public static async Task<T> GetAsync<T>(Func<Task<T?>> check, string expectation)
        where T : class
    {
        var stopwatch = Stopwatch.StartNew();

        while (stopwatch.Elapsed < Timeout)
        {
            if (await check() is { } result)
            {
                return result;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"Did not happen in {Timeout.TotalSeconds} seconds: {expectation}");
    }
}
