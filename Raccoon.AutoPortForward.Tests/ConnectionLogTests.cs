namespace Raccoon.AutoPortForward.Tests;

using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Xunit;

public sealed class ConnectionLogTests
{
    [Fact]
    public async Task ConnectionFailureIsLoggedOnce()
    {
        var logger = new RecordingLogger();
        using var worker = new Worker(logger, Options.Create(new SshSetting
        {
            Host = "127.0.0.1", Port = 22, Username = "test",
            PrivateKey = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".missing"),
            PortForwards = [], ReconnectDelay = 60
        }));
        await worker.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            await logger.Failed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
            await Task.Delay(100, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        finally
        {
            await worker.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        Assert.Single(logger.Errors);
    }

    [Fact]
    public async Task FailedConnectionRetriesAndStopsOnCancellation()
    {
        var logger = new RecordingLogger();
        using var worker = new Worker(logger, Options.Create(new SshSetting
        {
            Host = "127.0.0.1", Port = 22, Username = "test",
            PrivateKey = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".missing"),
            PortForwards = [], ReconnectDelay = 1
        }));
        await worker.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            await logger.Retried.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        finally
        {
            await worker.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        Assert.Equal(2, logger.Errors.Count);
    }

    private sealed class RecordingLogger : ILogger<Worker>
    {
        public ConcurrentQueue<string> Errors { get; } = new();

        public TaskCompletionSource Failed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Retried { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                Errors.Enqueue(formatter(state, exception));
                Failed.TrySetResult();
                if (Errors.Count == 2)
                {
                    Retried.TrySetResult();
                }
            }
        }
    }
}
