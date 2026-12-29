# Transports

The host speaks MCP. Stdio is the install default. The other two listeners are opt-in flags on the host process.

| Transport | How it starts | Default bind |
|---|---|---|
| stdio | The MCP client launches the host. No flag. | The client's pipes. |
| Streamable HTTP | `--mcp-http` or `--streamable-http` | `127.0.0.1:5055`, path `/mcp` |
| WebSocket | `--mcp-server` | `127.0.0.1:5050` |

Stdio and Streamable HTTP accept MCP protocol `2026-07-28` (`server/discover`) and earlier clients that open with `initialize`, such as `2025-11-25`. Streamable HTTP is stateless and keeps no session between requests.

WebSocket is the older listener. New remote setups should use Streamable HTTP. Binding beyond loopback needs the TLS and JWT settings in [configuration](configuration.md#remote-mcp-tls-jwt).

`occam connect` registers the stdio command. It does not open the HTTP port for you.

Stdout of a stdio host is MCP JSON only. Diagnostics go to stderr.
