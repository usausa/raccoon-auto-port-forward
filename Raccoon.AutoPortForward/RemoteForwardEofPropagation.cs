namespace Raccoon.AutoPortForward;

using System.Net.Sockets;
using System.Reflection;

using Renci.SshNet;
using Renci.SshNet.Messages.Connection;

internal static class RemoteForwardEofPropagation
{
    private static readonly PropertyInfo? SessionProperty =
        typeof(BaseClient).GetProperty("Session", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? EofHandlersField =
        typeof(Session).GetField(nameof(Session.ChannelEofReceived), BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly Type? ChannelType =
        typeof(Session).Assembly.GetType("Renci.SshNet.Channels.ChannelForwardedTcpip");

    private static readonly PropertyInfo? LocalChannelNumberProperty =
        ChannelType?.GetProperty("LocalChannelNumber", BindingFlags.Instance | BindingFlags.Public);

    private static readonly FieldInfo? SocketField =
        ChannelType?.GetField("_socket", BindingFlags.Instance | BindingFlags.NonPublic);

    public static bool Enable(SshClient client)
    {
        if ((EofHandlersField is null) || (LocalChannelNumberProperty is null) || (SocketField is null) || (SessionProperty?.GetValue(client) is not Session session))
        {
            return false;
        }

        session.ChannelEofReceived += OnChannelEofReceived;
        return true;
    }

    private static void OnChannelEofReceived(object? sender, MessageEventArgs<ChannelEofMessage> e)
    {
        if ((sender is null) || (EofHandlersField?.GetValue(sender) is not Delegate handlers) || (LocalChannelNumberProperty is null) || (SocketField is null))
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            var channel = handler.Target;
            if ((channel is not null) &&
                (channel.GetType() == ChannelType) &&
                (LocalChannelNumberProperty.GetValue(channel) is uint channelNumber) &&
                (channelNumber == e.Message.LocalChannelNumber))
            {
                ShutdownSend(SocketField.GetValue(channel) as Socket);
                return;
            }
        }
    }

    private static void ShutdownSend(Socket? socket)
    {
        if (socket is null)
        {
            return;
        }

        try
        {
            socket.Shutdown(SocketShutdown.Send);
        }
        catch (SocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
