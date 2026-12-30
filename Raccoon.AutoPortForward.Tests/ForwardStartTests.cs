namespace Raccoon.AutoPortForward.Tests;

using System.Net.Sockets;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Renci.SshNet;

using Xunit;

public sealed class ForwardStartTests
{
    [Fact]
    public void FailedPortDoesNotPreventSuccessfulPort()
    {
        var logger = new ErrorLogger();
        using var worker = new Worker(logger, Options.Create(new SshSetting()));
        using var good = new TestPort(false);
        using var bad = new TestPort(true);
        var failed = worker.StartForwardedPorts([good, bad], TestContext.Current.CancellationToken);
        Assert.Same(bad, Assert.Single(failed));
        Assert.True(good.Started);
        Assert.Equal(1, good.Starts);
        Assert.Equal(1, bad.Starts);
        Assert.False(good.Disposed);
        Assert.Same(bad.Error, logger.LastError);
        Assert.Equal(LogLevel.Warning, logger.Level);
        Assert.Contains("Forwarded port start failed", logger.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AllFailedPortsReturnToReconnectByThrowing()
    {
        using var worker = new Worker(NullLogger<Worker>.Instance, Options.Create(new SshSetting()));
        using var first = new TestPort(true);
        using var second = new TestPort(true);
        var error = Assert.Throws<AggregateException>(() => worker.StartForwardedPorts([first, second], TestContext.Current.CancellationToken));
        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.Equal(1, first.Starts);
        Assert.Equal(1, second.Starts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuccessfulAndEmptyCollectionsKeepWorking(bool empty)
    {
        using var worker = new Worker(NullLogger<Worker>.Instance, Options.Create(new SshSetting()));
        using var port = new TestPort(false);
        Assert.Empty(worker.StartForwardedPorts(empty ? [] : [port], TestContext.Current.CancellationToken));
        Assert.Equal(!empty, port.Started);
    }

    [Fact]
    public void CancellationBeforeStartDoesNotStartPorts()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        using var worker = new Worker(NullLogger<Worker>.Instance, Options.Create(new SshSetting()));
        using var port = new TestPort(false);
        Assert.Throws<OperationCanceledException>(() => worker.StartForwardedPorts([port], cancel.Token));
        Assert.Equal(0, port.Starts);
    }

    [Fact]
    public void CancellationDuringStartIsPreserved()
    {
        using var cancel = new CancellationTokenSource();
        using var worker = new Worker(NullLogger<Worker>.Instance, Options.Create(new SshSetting()));
        using var port = new TestPort(false, cancel);
        Assert.Throws<OperationCanceledException>(() => worker.StartForwardedPorts([port], cancel.Token));
    }

    private sealed class TestPort(bool fail, CancellationTokenSource? cancel = null) : ForwardedPort
    {
        public int Starts { get; private set; }

        public bool Started { get; private set; }

        public bool Disposed { get; private set; }

        public SocketException? Error { get; private set; }

        public override bool IsStarted => Started;

        public override void Start()
        {
            Starts++;
            if (cancel is not null)
            {
                cancel.Cancel();
                cancel.Token.ThrowIfCancellationRequested();
            }
            if (fail)
            {
                Error = new SocketException((int)SocketError.AddressAlreadyInUse);
                throw Error;
            }
            Started = true;
        }

        public override void Stop() => Started = false;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Disposed = true;
                Started = false;
            }
            base.Dispose(disposing);
        }

        protected override void StartPort() => Start();

        protected override void CheckDisposed() => ObjectDisposedException.ThrowIf(Disposed, this);
    }

    private sealed class ErrorLogger : ILogger<Worker>
    {
        public Exception? LastError { get; private set; }

        public LogLevel? Level { get; private set; }

        public string Message { get; private set; } = string.Empty;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null)
            {
                LastError = exception;
                Level = logLevel;
                Message = formatter(state, exception);
            }
        }
    }
}
