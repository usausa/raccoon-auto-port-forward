using Microsoft.Extensions.Options;

using Raccoon.AutoPortForward;

using Serilog;

Directory.SetCurrentDirectory(AppContext.BaseDirectory);

var builder = Host.CreateApplicationBuilder(args);

// Service
builder.Services
    .AddWindowsService()
    .AddSystemd();

// Logging
builder.Logging.ClearProviders();
builder.Services.AddSerilog(options =>
{
    options.ReadFrom.Configuration(builder.Configuration);
});

// Setting
builder.Services.AddSingleton<IValidateOptions<SshSetting>, SshSettingValidator>();
builder.Services.AddOptions<SshSetting>()
    .Bind(builder.Configuration.GetSection("SSH"))
    .ValidateOnStart();

// Worker
builder.Services.AddHostedService<Worker>();

// Build
using var host = builder.Build();

var log = host.Services.GetRequiredService<ILogger<Program>>();

// Startup information
ThreadPool.GetMinThreads(out var workerThreads, out var completionPortThreads);
log.InfoServiceStart();
log.InfoServiceSettingsEnvironment(typeof(Program).Assembly.GetName().Version, Environment.Version, Environment.CurrentDirectory);
log.InfoServiceSettingsGC(GCSettings.IsServerGC, GCSettings.LatencyMode, GCSettings.LargeObjectHeapCompactionMode);
log.InfoServiceSettingsThreadPool(workerThreads, completionPortThreads);

// Run
await host.RunAsync();
