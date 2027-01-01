namespace Raccoon.AutoPortForward.Tests;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Xunit;

public sealed class SettingTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public async Task InvalidSshPortPreventsHostStartup(int port)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IValidateOptions<SshSetting>, SshSettingValidator>();
        builder.Services.AddOptions<SshSetting>().Configure(setting =>
        {
            setting.Host = "localhost";
            setting.Port = port;
            setting.Username = "user";
            setting.PrivateKey = "user.key";
            setting.PortForwards = [new PortForwardsSetting { BoundPort = 8080, Host = "localhost", Port = 80 }];
        }).ValidateOnStart();
        using var host = builder.Build();

        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken)).ConfigureAwait(true);
    }

    [Fact]
    public void MissingForwardListIsInvalid()
    {
        var setting = new SshSetting { Host = "localhost", Port = 22, Username = "user", PrivateKey = "user.key" };

        Assert.True(new SshSettingValidator().Validate(Options.DefaultName, setting).Failed);
    }

    [Theory]
    [InlineData(0u, 80u, false)]
    [InlineData(1u, 1u, true)]
    [InlineData(65535u, 65535u, true)]
    [InlineData(65536u, 80u, false)]
    [InlineData(8080u, 0u, false)]
    public void ValidatesForwardPorts(uint boundPort, uint port, bool valid)
    {
        var setting = new SshSetting
        {
            Host = "localhost", Port = 22, Username = "user", PrivateKey = "user.key",
            PortForwards = [new PortForwardsSetting { BoundPort = boundPort, Host = "localhost", Port = port }]
        };

        Assert.Equal(valid, new SshSettingValidator().Validate(Options.DefaultName, setting).Succeeded);
    }

    [Fact]
    public void AllInvalidItemsAreReported()
    {
        var setting = new SshSetting
        {
            Host = "localhost", Port = 0, Username = "user", PrivateKey = "user.key",
            PortForwards =
            [
                new PortForwardsSetting { BoundPort = 8080, Host = "localhost", Port = 80 },
                new PortForwardsSetting { BoundPort = 8081, Port = 80 }
            ]
        };

        var result = new SshSettingValidator().Validate(Options.DefaultName, setting);

        Assert.Equal(
            ["SSH:Port must be between 1 and 65535.", "SSH:PortForwards:1:Host is required."],
            result.Failures);
    }
}
