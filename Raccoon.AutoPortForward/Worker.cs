namespace Raccoon.AutoPortForward;

using System.Diagnostics;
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

    private ForwardedPort?[] forwardedPorts = [];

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
        var keepAliveInterval = TimeSpan.FromSeconds(setting.KeepAliveInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            var connecting = false;
            try
            {
                if ((client is null) || !client.IsConnected)
                {
                    connecting = true;
                    await SetupConnection(stoppingToken);
                    connecting = false;
                }

                if (client is not null)
                {
                    var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Volatile.Write(ref disconnectSignal, tcs);

                    var lastStart = Stopwatch.GetTimestamp();
                    var lastKeepAlive = lastStart;
                    while (client.IsConnected && !stoppingToken.IsCancellationRequested)
                    {
                        var delayTask = Task.Delay(1000, stoppingToken);
                        var completed = await Task.WhenAny(tcs.Task, delayTask);
                        if (completed == tcs.Task)
                        {
                            break;
                        }

                        if ((keepAliveInterval > TimeSpan.Zero) && (Stopwatch.GetElapsedTime(lastKeepAlive) >= keepAliveInterval))
                        {
                            var currentClient = client;
                            if (!await Task.Run(() => IsResponding(currentClient), stoppingToken).WaitAsync(stoppingToken))
                            {
                                log.ErrorNotResponding(setting.ConnectTimeout);
                                client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(1);
                                break;
                            }
                            lastKeepAlive = Stopwatch.GetTimestamp();
                        }

                        if (Stopwatch.GetElapsedTime(lastStart) >= reconnectDelay)
                        {
                            StartForwardedPorts(client, stoppingToken);
                            lastStart = Stopwatch.GetTimestamp();
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                if (!connecting)
                {
                    log.ErrorUnhandledException(e);
                }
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
                Timeout = TimeSpan.FromSeconds(setting.ConnectTimeout),
                RetryAttempts = 1
            };
            if (setting.DisableCompression)
            {
                ci.CompressionAlgorithms.Clear();
                ci.CompressionAlgorithms.Add("none", null);
            }

            client = new SshClient(ci);
            await client.ConnectAsync(stoppingToken);
            client.ErrorOccurred += ClientOnErrorOccurred;

            log.InfoClientConnected();

            if (setting.PortForwards.Any(static x => x.Remote) && !RemoteForwardEofPropagation.Enable(client))
            {
                log.WarningRemoteForwardEofPropagationUnavailable();
            }

            forwardedPorts = new ForwardedPort?[setting.PortForwards.Length];
            StartForwardedPorts(client, stoppingToken);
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

    private static bool IsResponding(SshClient currentClient)
    {
        try
        {
            using var command = currentClient.CreateCommand("exit");
            _ = command.ExecuteAsync();
            return true;
        }
        catch (SshOperationTimeoutException)
        {
            return false;
        }
        catch (SshException)
        {
            return true;
        }
    }

    private void StartForwardedPorts(SshClient currentClient, CancellationToken stoppingToken)
    {
        for (var i = 0; i < forwardedPorts.Length; i++)
        {
            stoppingToken.ThrowIfCancellationRequested();

            var forwardedPort = forwardedPorts[i];
            if (forwardedPort is { IsStarted: true })
            {
                continue;
            }

            var forward = setting.PortForwards[i];
            try
            {
                if (forwardedPort is null)
                {
#pragma warning disable CA2000
                    forwardedPort = forward.Remote
                        ? new ForwardedPortRemote(forward.BoundHost, forward.BoundPort, forward.Host, forward.Port)
                        : new ForwardedPortLocal(forward.BoundHost, forward.BoundPort, forward.Host, forward.Port);
#pragma warning restore CA2000
                    forwardedPort.Exception += (_, e) => PortOnException(forward, e.Exception);
                    currentClient.AddForwardedPort(forwardedPort);
                    forwardedPorts[i] = forwardedPort;
                }

                forwardedPort.Start();
            }
            catch (Exception e) when (e is SshException or SocketException)
            {
                log.WarningPortStartFailed(e, forward.Remote ? "remote" : "local", forward.BoundHost, forward.BoundPort, forward.Host, forward.Port);
            }
        }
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

    private void PortOnException(PortForwardsSetting forward, Exception e)
    {
        if (e is not SshConnectionException)
        {
            log.WarningPortChannelFailed(e, forward.Remote ? "remote" : "local", forward.BoundHost, forward.BoundPort, forward.Host, forward.Port);
        }
    }

    private void ClientOnErrorOccurred(object? sender, ExceptionEventArgs e)
    {
        log.ErrorErrorOccurred(e.Exception);

        Volatile.Read(ref disconnectSignal)?.TrySetResult(true);
    }
}
