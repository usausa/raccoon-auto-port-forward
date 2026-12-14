namespace Raccoon.AutoPortForward.Tests;

using System.Globalization;
using System.Net;
using System.Net.Sockets;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

public sealed class RemoteForwardTest
{
    private const int RemotePort = 18443;

    [Fact]
    public async Task ClientCloseIsPropagatedToTarget()
    {
        var host = Environment.GetEnvironmentVariable("RACCOON_TEST_SSH_HOST");
        var port = Environment.GetEnvironmentVariable("RACCOON_TEST_SSH_PORT");
        var user = Environment.GetEnvironmentVariable("RACCOON_TEST_SSH_USER");
        var key = Environment.GetEnvironmentVariable("RACCOON_TEST_SSH_KEY");
        if ((host is null) || (port is null) || (user is null) || (key is null))
        {
            Assert.Skip("SSH server is not configured.");
        }

        var cancel = TestContext.Current.CancellationToken;

        using var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        var targetPort = ((IPEndPoint)target.LocalEndpoint).Port;

        var setting = new SshSetting
        {
            Host = host,
            Port = Int32.Parse(port, CultureInfo.InvariantCulture),
            Username = user,
            PrivateKey = key,
            PortForwards =
            [
                new PortForwardsSetting { Remote = true, BoundHost = host, BoundPort = RemotePort, Host = "127.0.0.1", Port = (uint)targetPort }
            ]
        };

        using var worker = new Worker(NullLogger<Worker>.Instance, Options.Create(setting));
        await worker.StartAsync(cancel);

        var read = await CloseClientAndReadTargetAsync(target, host, cancel);

        await worker.StopAsync(cancel);

        Assert.Equal(0, read);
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
