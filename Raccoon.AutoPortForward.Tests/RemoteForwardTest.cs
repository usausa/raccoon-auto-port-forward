namespace Raccoon.AutoPortForward.Tests;

using System.Globalization;
using System.Net;
using System.Net.Sockets;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Renci.SshNet;

using Xunit;

public sealed class RemoteForwardTest
{
    private const int RemotePort = 18443;

    private const int OtherRemotePort = 18444;

    [Fact]
    public async Task ClientCloseIsPropagatedToTarget()
    {
        var setting = CreateSetting();
        var host = setting.Host;
        var cancel = TestContext.Current.CancellationToken;

        using var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        var targetPort = ((IPEndPoint)target.LocalEndpoint).Port;

        setting.PortForwards =
        [
            new PortForwardsSetting { Remote = true, BoundHost = host, BoundPort = RemotePort, Host = "127.0.0.1", Port = (uint)targetPort }
        ];

        using var worker = new Worker(NullLogger<Worker>.Instance, Options.Create(setting));
        await worker.StartAsync(cancel);

        var read = await CloseClientAndReadTargetAsync(target, host, cancel);

        await worker.StopAsync(cancel);

        Assert.Equal(0, read);
    }

    [Fact]
    public async Task OccupiedPortIsStartedAfterRelease()
    {
        var setting = CreateSetting();
        var host = setting.Host;
        var cancel = TestContext.Current.CancellationToken;

        using var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        var targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
        using var otherTarget = new TcpListener(IPAddress.Loopback, 0);
        otherTarget.Start();
        var otherTargetPort = ((IPEndPoint)otherTarget.LocalEndpoint).Port;

        using var keyFile = new PrivateKeyFile(setting.PrivateKey);
        using var holder = new SshClient(host, setting.Port, setting.Username, keyFile);
        await holder.ConnectAsync(cancel);
        using var held = new ForwardedPortRemote(host, RemotePort, "127.0.0.1", (uint)targetPort);
        holder.AddForwardedPort(held);
        held.Start();

        setting.ReconnectDelay = 1;
        setting.PortForwards =
        [
            new PortForwardsSetting { Remote = true, BoundHost = host, BoundPort = RemotePort, Host = "127.0.0.1", Port = (uint)targetPort },
            new PortForwardsSetting { Remote = true, BoundHost = host, BoundPort = OtherRemotePort, Host = "127.0.0.1", Port = (uint)otherTargetPort }
        ];

        using var worker = new Worker(NullLogger<Worker>.Instance, Options.Create(setting));
        await worker.StartAsync(cancel);

        Assert.True(await IsForwardedAsync(otherTarget, host, OtherRemotePort, cancel));

        held.Stop();

        Assert.True(await IsForwardedAsync(target, host, RemotePort, cancel));

        await worker.StopAsync(cancel);
    }

    private static SshSetting CreateSetting()
    {
        var host = Environment.GetEnvironmentVariable("RACCOON_TEST_SSH_HOST");
        var port = Environment.GetEnvironmentVariable("RACCOON_TEST_SSH_PORT");
        var user = Environment.GetEnvironmentVariable("RACCOON_TEST_SSH_USER");
        var key = Environment.GetEnvironmentVariable("RACCOON_TEST_SSH_KEY");
        if ((host is null) || (port is null) || (user is null) || (key is null))
        {
            Assert.Skip("SSH server is not configured.");
        }

        return new SshSetting
        {
            Host = host,
            Port = Int32.Parse(port, CultureInfo.InvariantCulture),
            Username = user,
            PrivateKey = key
        };
    }

    private static async Task<bool> IsForwardedAsync(TcpListener target, string host, int port, CancellationToken cancel)
    {
        var timeout = DateTime.UtcNow.AddSeconds(15);
        while (!target.Pending() && (DateTime.UtcNow < timeout))
        {
            using var client = await ConnectAsync(host, port, cancel).ConfigureAwait(false);
            await Task.Delay(500, cancel).ConfigureAwait(false);
        }

        if (!target.Pending())
        {
            return false;
        }

        using var server = await target.AcceptTcpClientAsync(cancel).ConfigureAwait(false);
        return true;
    }

    private static async Task<int> CloseClientAndReadTargetAsync(TcpListener target, string host, CancellationToken cancel)
    {
        using var client = await ConnectAsync(host, RemotePort, cancel).ConfigureAwait(false);
        using var server = await target.AcceptTcpClientAsync(cancel).AsTask().WaitAsync(TimeSpan.FromSeconds(10), cancel).ConfigureAwait(false);

        await server.GetStream().WriteAsync(new byte[] { 0x10, 0x00, 0x00, 0x80, 0x00, 0x00, 0x00, 0x08 }, cancel).ConfigureAwait(false);
        var buffer = new byte[8];
        await client.GetStream().ReadExactlyAsync(buffer, cancel).ConfigureAwait(false);
        client.Close();

        return await server.GetStream().ReadAsync(new byte[16], cancel).AsTask().WaitAsync(TimeSpan.FromSeconds(3), cancel).ConfigureAwait(false);
    }

    private static async Task<TcpClient> ConnectAsync(string host, int port, CancellationToken cancel)
    {
        var timeout = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var client = new TcpClient();
            try
            {
                await client.ConnectAsync(host, port, cancel).ConfigureAwait(false);
                var connected = client;
                client = null;
                return connected;
            }
            catch (SocketException) when (DateTime.UtcNow < timeout)
            {
            }
            finally
            {
                client?.Dispose();
            }

            await Task.Delay(200, cancel).ConfigureAwait(false);
        }
    }
}
