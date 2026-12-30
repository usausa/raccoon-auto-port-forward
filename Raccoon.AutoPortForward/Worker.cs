namespace Raccoon.AutoPortForward;

using System.Collections.Concurrent;
using System.Net.Sockets;

using Microsoft.Extensions.Options;

using Renci.SshNet;
using Renci.SshNet.Common;

internal sealed class Worker : BackgroundService
{
    private readonly ILogger<Worker> log;

    private readonly SshSetting setting;

#pragma warning disable CA2213
    private SshClient? client;
#pragma warning restore CA2213

    private TaskCompletionSource<bool>? disconnectSignal;

    public Worker(
        ILogger<Worker> log,
        IOptions<SshSetting> setting)
    {
        this.log = log;
        this.setting = setting.Value;
    }

    public override void Dispose()
    {
        DisposeClient();

        base.Dispose();
    }

#pragma warning disable CA1031
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reconnectDelay = TimeSpan.FromSeconds(setting.ReconnectDelay);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if ((client is null) || !client.IsConnected)
                {
                    await SetupConnection(stoppingToken);
                }

                if (client is not null)
                {
                    var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Volatile.Write(ref disconnectSignal, tcs);

                    while (client.IsConnected && !stoppingToken.IsCancellationRequested)
                    {
                        var delayTask = Task.Delay(1000, stoppingToken);
                        var completed = await Task.WhenAny(tcs.Task, delayTask);
                        if (completed == tcs.Task)
                        {
                            break;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                log.ErrorUnhandledException(e);
            }
            finally
            {
                Volatile.Write(ref disconnectSignal, null);

                DisposeClient();
            }

            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(reconnectDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
#pragma warning restore CA1031

    private async ValueTask SetupConnection(CancellationToken stoppingToken)
    {
        try
        {
            var ci = new ConnectionInfo(setting.Host, setting.Port, setting.Username, new PrivateKeyAuthenticationMethod(setting.Username, new PrivateKeyFile(setting.PrivateKey, setting.Passphrase)))
            {
                Timeout = TimeSpan.FromSeconds(setting.ConnectTimeout)
            };
            if (setting.DisableCompression)
            {
                ci.CompressionAlgorithms.Clear();
                ci.CompressionAlgorithms.Add("none", null);
            }

            client = new SshClient(ci)
            {
                KeepAliveInterval = TimeSpan.FromSeconds(setting.KeepAliveInterval)
            };
            client.ErrorOccurred += ClientOnErrorOccurred;

            await client.ConnectAsync(stoppingToken);

            log.InfoClientConnected();

            if (setting.PortForwards.Any(static x => x.Remote) && !RemoteForwardEofPropagation.Enable(client))
            {
                log.WarningRemoteForwardEofPropagationUnavailable();
            }

            var forwardedPorts = new List<ForwardedPort>(setting.PortForwards.Length);
            foreach (var forward in setting.PortForwards)
            {
#pragma warning disable CA2000
                var forwardedPort = forward.Remote
                    ? (ForwardedPort)new ForwardedPortRemote(forward.BoundHost, forward.BoundPort, forward.Host, forward.Port)
                    : new ForwardedPortLocal(forward.BoundHost, forward.BoundPort, forward.Host, forward.Port);
#pragma warning restore CA2000
                client.AddForwardedPort(forwardedPort);
                forwardedPorts.Add(forwardedPort);
            }

            var failedPorts = StartForwardedPorts(forwardedPorts, stoppingToken);
            foreach (var failedPort in failedPorts)
            {
                try
                {
                    client.RemoveForwardedPort(failedPort);
                }
                catch (Exception e) when (e is SshException or SocketException or ObjectDisposedException or IOException)
                {
                    log.WarningPortStopFailed(e, e.GetType().Name);
                }
                finally
                {
                    try
                    {
                        failedPort.Dispose();
                    }
                    catch (Exception e) when (e is SshException or SocketException or ObjectDisposedException or IOException)
                    {
                        log.WarningPortStopFailed(e, e.GetType().Name);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            DisposeClient();
            throw;
        }
        catch (Exception e)
        {
            log.ErrorConnectFailed(e);

            DisposeClient();
            throw;
        }
    }

    internal IReadOnlyList<ForwardedPort> StartForwardedPorts(IReadOnlyList<ForwardedPort> forwardedPorts, CancellationToken stoppingToken)
    {
        stoppingToken.ThrowIfCancellationRequested();
        var failures = new ConcurrentBag<(ForwardedPort Port, Exception Error)>();
        Parallel.ForEach(forwardedPorts, new ParallelOptions { CancellationToken = stoppingToken }, forwardedPort =>
        {
            try
            {
                stoppingToken.ThrowIfCancellationRequested();
                forwardedPort.Start();
            }
            catch (Exception e) when (e is SshException or SocketException or InvalidOperationException or IOException)
            {
                failures.Add((forwardedPort, e));
                var (kind, boundHost, boundPort, host, port) = forwardedPort switch
                {
                    ForwardedPortLocal local => ("local", local.BoundHost, local.BoundPort, local.Host, local.Port),
                    ForwardedPortRemote remote => ("remote", remote.BoundHost, remote.BoundPort, remote.Host, remote.Port),
                    _ => (forwardedPort.GetType().Name, string.Empty, 0u, string.Empty, 0u)
                };
                log.WarningPortStartFailed(e, kind, boundHost, boundPort, host, port);
            }
        });
        if ((forwardedPorts.Count > 0) && (failures.Count == forwardedPorts.Count))
        {
            throw new AggregateException("All forwarded ports failed to start.", failures.Select(failure => failure.Error));
        }
        return failures.Select(failure => failure.Port).ToArray();
    }

    private void DisposeClient()
    {
        var currentClient = Interlocked.Exchange(ref client, null);
        if (currentClient is null)
        {
            return;
        }

        currentClient.ErrorOccurred -= ClientOnErrorOccurred;

        foreach (var forwardedPort in currentClient.ForwardedPorts)
        {
            try
            {
                forwardedPort.Stop();
            }
            catch (SshException e)
            {
                log.WarningPortStopFailed(e, e.GetType().Name);
            }
            catch (SocketException e)
            {
                log.WarningPortStopFailed(e, e.GetType().Name);
            }
            catch (ObjectDisposedException e)
            {
                log.WarningPortStopFailed(e, e.GetType().Name);
            }
        }

        try
        {
            currentClient.Dispose();
        }
        catch (SshException e)
        {
            log.WarningClientDisposalFailed(e, e.GetType().Name);
        }
        catch (SocketException e)
        {
            log.WarningClientDisposalFailed(e, e.GetType().Name);
        }
    }

    private void ClientOnErrorOccurred(object? sender, ExceptionEventArgs e)
    {
        log.ErrorErrorOccurred(e.Exception);

        Volatile.Read(ref disconnectSignal)?.TrySetResult(true);
    }
}
