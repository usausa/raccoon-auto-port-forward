# AutoPortForward

- SSH port forward client

## Configuration (appsettings.json)

| Section | Key | Default | Description |
| --- | --- | --- | --- |
| `SSH` | `Host` / `Port` | | SSH server |
| | `Username` | | User name |
| | `PrivateKey` | | Private key file (relative to the executable) |
| | `Passphrase` | | Passphrase of the key. Use the `SSH__Passphrase` environment variable instead of the file |
| | `ConnectTimeout` | `15` | Timeout for connecting and for server replies (seconds) |
| | `ReconnectDelay` | `10` | Delay before reconnecting or retrying a failed forward (seconds) |
| | `KeepAliveInterval` | `30` | Interval for checking that the server responds (seconds, 0 disables) |
| | `DisableCompression` | `true` | Disable compression |
| `SSH:PortForwards` | `Remote` | `false` | `false`: local forward, `true`: remote forward |
| | `BoundHost` / `BoundPort` | `127.0.0.1` / | Listen address / port |
| | `Host` / `Port` | | Target host / port |

- A remote forward on a non-loopback address requires `GatewayPorts` on the SSH server.
- The server is checked by running `exit`. If the key is restricted to a command that never ends, set `KeepAliveInterval` to 0, because each check leaves a process on the server.
