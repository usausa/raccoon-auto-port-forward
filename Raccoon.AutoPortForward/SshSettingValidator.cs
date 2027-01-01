namespace Raccoon.AutoPortForward;

using Microsoft.Extensions.Options;

internal sealed class SshSettingValidator : IValidateOptions<SshSetting>
{
    public ValidateOptionsResult Validate(string? name, SshSetting options)
    {
        var builder = new ValidateOptionsResultBuilder();
        if (String.IsNullOrWhiteSpace(options.Host))
        {
            builder.AddError("SSH:Host is required.");
        }
        if (options.Port is < 1 or > 65535)
        {
            builder.AddError("SSH:Port must be between 1 and 65535.");
        }
        if (String.IsNullOrWhiteSpace(options.Username))
        {
            builder.AddError("SSH:Username is required.");
        }
        if (String.IsNullOrWhiteSpace(options.PrivateKey))
        {
            builder.AddError("SSH:PrivateKey is required.");
        }
        if (options.KeepAliveInterval < 0)
        {
            builder.AddError("SSH:KeepAliveInterval must be non-negative.");
        }
        if (options.ReconnectDelay < 1)
        {
            builder.AddError("SSH:ReconnectDelay must be at least 1.");
        }
        if (options.ConnectTimeout < 1)
        {
            builder.AddError("SSH:ConnectTimeout must be at least 1.");
        }
        if (options.PortForwards.Length == 0)
        {
            builder.AddError("SSH:PortForwards must contain at least one entry.");
        }
        for (var i = 0; i < options.PortForwards.Length; i++)
        {
            var forward = options.PortForwards[i];
            if (String.IsNullOrWhiteSpace(forward.BoundHost))
            {
                builder.AddError($"SSH:PortForwards:{i}:BoundHost is required.");
            }
            if (forward.BoundPort is < 1 or > 65535)
            {
                builder.AddError($"SSH:PortForwards:{i}:BoundPort must be between 1 and 65535.");
            }
            if (String.IsNullOrWhiteSpace(forward.Host))
            {
                builder.AddError($"SSH:PortForwards:{i}:Host is required.");
            }
            if (forward.Port is < 1 or > 65535)
            {
                builder.AddError($"SSH:PortForwards:{i}:Port must be between 1 and 65535.");
            }
        }
        return builder.Build();
    }
}
