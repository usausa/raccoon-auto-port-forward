namespace Raccoon.AutoPortForward;

internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Service start.")]
    public static partial void InfoServiceStart(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Environment: version=[{version}], runtime=[{runtime}], directory=[{directory}]")]
    public static partial void InfoServiceSettingsEnvironment(this ILogger logger, Version? version, Version runtime, string directory);

    [LoggerMessage(Level = LogLevel.Information, Message = "GCSettings: serverGC=[{isServerGC}], latencyMode=[{latencyMode}], largeObjectHeapCompactionMode=[{largeObjectHeapCompactionMode}]")]
    public static partial void InfoServiceSettingsGC(this ILogger logger, bool isServerGC, GCLatencyMode latencyMode, GCLargeObjectHeapCompactionMode largeObjectHeapCompactionMode);

    [LoggerMessage(Level = LogLevel.Information, Message = "ThreadPool: workerThreads=[{workerThreads}], completionPortThreads=[{completionPortThreads}]")]
    public static partial void InfoServiceSettingsThreadPool(this ILogger logger, int workerThreads, int completionPortThreads);

    // Information

    [LoggerMessage(Level = LogLevel.Information, Message = "Client connected.")]
    public static partial void InfoClientConnected(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client disposal failed because the SSH session was already unavailable. exceptionType=[{exceptionType}]")]
    public static partial void WarningClientDisposalFailed(this ILogger logger, Exception ex, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Forwarded port stop failed. exceptionType=[{exceptionType}]")]
    public static partial void WarningPortStopFailed(this ILogger logger, Exception ex, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Forwarded port channel failed. kind=[{kind}], bind=[{boundHost}:{boundPort}], target=[{host}:{port}]")]
    public static partial void WarningPortChannelFailed(this ILogger logger, Exception ex, string kind, string boundHost, uint boundPort, string host, uint port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Forwarded port start failed. kind=[{kind}], bind=[{boundHost}:{boundPort}], target=[{host}:{port}]")]
    public static partial void WarningPortStartFailed(this ILogger logger, Exception ex, string kind, string boundHost, uint boundPort, string host, uint port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Remote forward EOF propagation is not available.")]
    public static partial void WarningRemoteForwardEofPropagationUnavailable(this ILogger logger);

    // Error

    [LoggerMessage(Level = LogLevel.Error, Message = "Connect failed.")]
    public static partial void ErrorConnectFailed(this ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception.")]
    public static partial void ErrorUnhandledException(this ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Error occurred.")]
    public static partial void ErrorErrorOccurred(this ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Server is not responding. timeout=[{timeout}]")]
    public static partial void ErrorNotResponding(this ILogger logger, int timeout);
}
