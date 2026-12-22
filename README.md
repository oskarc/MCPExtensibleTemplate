# MCP Server Template

A governed [Model Context Protocol](https://modelcontextprotocol.io/) (MCP) server, built on .NET 10 and the official
[C# MCP SDK](https://github.com/modelcontextprotocol/csharp-sdk). One server carries many API integrations ("providers"),
for a small team or a whole organisation. **The frame** around them decides who may use what, and no provider can switch it
off.

Three providers come with it, as examples to replace with your own: SMHI weather forecasts, SMHI historical observations,
and JSONPlaceholder, a fake REST API for demonstration.

## What it does and does not do today

**Built**

- **Identity.** Over HTTP, every request carries a bearer token from an identity provider you configure. Each provider
  answers to exactly one of them.
- **A policy per provider.** Every tool, resource and prompt declares its scope; every tool also its risk class and limits.
  Anything undeclared stops the server from starting. A kind of request nobody governs is refused.
- **Risk gates.** A tool that writes needs a token issued in the last five minutes. An irreversible one needs one from the
  last minute, and a single-use confirmation tied to the exact arguments.
- **Limits.** Per address before sign-in, then per caller and per tool, shared by every instance through Redis.
- **Complete audit of requests.** Each decision is on a chained file before it takes effect. A change that cannot be
  recorded is not made.
- **Safe defaults.** With no environment set the server runs as Production, and it refuses to start without what
  Production needs.

**Not built yet**

- **Nothing shuts a caller off.** The server refuses, records and alerts, each time. It does not count refusals, suspend a
  caller or revoke a token. Until it does, that is
  [done by hand at the identity provider](docs/09-ACCESS-AND-ENFORCEMENT.md#shutting-a-caller-off-today).
- **Outbound calls are neither guarded nor recorded.** The hosts a provider declares are checked at startup, not on each
  call.
- **Tool descriptions are not pinned**, so a changed one reaches clients unnoticed.

The rules, built and planned, are in [Access and enforcement](docs/09-ACCESS-AND-ENFORCEMENT.md). The order of the work is
in the [roadmap](docs/06-SECURITY-ROADMAP.md), and what is unfinished in
[Open work](docs/deferred/OPEN-WORK.md).

## Project Structure

```
├── McpServerTemplate/              # The server
│   ├── Program.cs                  # Entry point: settings read once, transport, logging, exit codes
│   ├── Infrastructure/
│   │   ├── Frame/                  # Policies, request gate, limits, confirmation, startup checks
│   │   ├── Audit/                  # The audit trail: events, the chained file, --verify-audit, the collector copy
│   │   ├── Identity/               # Bearer tokens, one scheme per identity provider
│   │   └── HttpServerComposition.cs  # The HTTP host: listener, allowed hosts, proxies, per-address limit, /mcp
│   ├── Providers/                  # JsonPlaceholder, Smhi, SmhiObs, and BuiltInProviders.cs, which lists them
│   └── appsettings*.json           # Base, Development and Production settings
├── McpServerTemplate.Tests/        # The fast suite
├── McpServerTemplate.E2E/          # The end-to-end suite: the shipped image, run in containers
├── McpServerTemplate.E2EHost/      # Test-only host; never in the shipped image
├── McpServerTemplate.TestIssuer/   # Test-only token issuer; never in the shipped image
├── McpServerTemplate.Testing/      # Test identity provider and certificates, shared by the suites
├── Dockerfile                      # The shipped image
├── scripts/                        # e2e-sabotage.sh (shows each end-to-end test can fail), secret-scan.sh
└── docs/                           # Start at docs/README.md
```

## Quick Start

### Prerequisites

- [.NET SDK 10.0.405](https://dotnet.microsoft.com/download/dotnet/10.0) — this exact version: `global.json` pins it and does not roll forward to a newer one
- [Docker](https://www.docker.com/), to run the tests: the fast suite starts Valkey, an open-source Redis, in a container, and the end-to-end suite builds the server's image with `docker buildx` and runs it

### Build

```bash
dotnet build McpServerTemplate.sln
```

If the restore stops on `NU1901`–`NU1904`, a package has a published vulnerability. That is the audit doing its work, and
the message names the package: raise it to a fixed version.

### Run in stdio mode (IDE / local)

stdio runs only in Development; with no environment set the server runs as Production and refuses it.

```bash
cd McpServerTemplate
export ASPNETCORE_ENVIRONMENT=Development    # PowerShell: $env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run
```

The server communicates over stdin/stdout using the MCP protocol, as the Development principal declared under `Development:DevPrincipal`, through the same checks an HTTP caller meets. Connect it from any MCP-compatible client (VS Code, Claude Desktop, etc.).

### Run in HTTP mode (hosted)

HTTP mode needs an identity provider that issues the bearer tokens callers present:

```bash
cd McpServerTemplate
export ASPNETCORE_ENVIRONMENT=Development
export Transport=http
export Authentication__Resource=https://localhost:3001/mcp
export Authentication__IdentityProviders__corp__Authority=https://your-idp/realms/corp
export Authentication__IdentityProviders__corp__Issuer=https://your-idp/realms/corp
export Authentication__IdentityProviders__corp__ClientIdClaim=azp        # Keycloak puts the client in azp
export Authentication__IdentityProviders__corp__Algorithms__0=RS256
export Authentication__IdentityProviders__corp__ScopeCatalog__0=weather:read
export Authentication__IdentityProviders__corp__ScopeCatalog__1=observations:read
export Authentication__IdentityProviders__corp__ScopeCatalog__2=demo:read
export Authentication__IdentityProviders__corp__ScopeCatalog__3=demo:write
dotnet run
```

The MCP endpoint is `http://localhost:3001/mcp`, the path `Authentication:Resource` names (startup refuses a resource at any other path). Every request carries a token; without one the server answers `401`, naming its resource metadata so a client knows where to sign in.

This local run listens on plain http, while `Authentication:Resource` is — as it must be — an https address. That is enough to call the server with a token you fetched yourself, as below. A standard MCP client that signs in on its own follows the https address in the metadata, and does not reach a plain-http listener: for that, put TLS in front of the server, as the deployment in [docs/04-CONFIGURATION.md](docs/04-CONFIGURATION.md) does. Development is for this machine only: an `HttpTransport:BindAddress` that is not loopback stops the server.

```bash
curl http://localhost:3001/healthz
curl -X POST http://localhost:3001/mcp -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" -H "Accept: application/json, text/event-stream" \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/list"}'
```

Outside Development it also needs `Limits:Redis`, `Providers:Enabled`, a declared proxy and, on any address that is not loopback, `HttpTransport:AllowedHosts`. See [docs/04-CONFIGURATION.md](docs/04-CONFIGURATION.md).

### Run tests

With Docker running:

```bash
dotnet test McpServerTemplate.Tests    # the fast suite, about half a minute
dotnet test McpServerTemplate.E2E      # the end-to-end suite: builds the image and runs it in containers, a few minutes
```

`dotnet test McpServerTemplate.sln` runs both. The end-to-end suite needs the Docker CLI with its `buildx` plugin, talking to the same engine the tests reach; a running Docker alone is not enough. See [docs/03-TESTING-STRATEGY.md](docs/03-TESTING-STRATEGY.md).

## Client Configuration

Claude Desktop (`claude_desktop_config.json`) and Cursor (its MCP settings) read this form. VS Code (`.vscode/mcp.json`)
reads the same with `servers` in place of `mcpServers`.

```json
{
  "mcpServers": {
    "weather": {
      "command": "dotnet",
      "args": ["run", "--project", "/absolute/path/to/McpServerTemplate"],
      "env": { "ASPNETCORE_ENVIRONMENT": "Development" }
    }
  }
}
```

To reach a running HTTP instance, pass a token. A client that supports MCP authorization finds the identity provider from
the server's `401` instead, and needs the server at the https address `Authentication:Resource` names: behind TLS, not the
plain-http local run above.

```json
{
  "mcpServers": {
    "weather": {
      "url": "http://localhost:3001/mcp",
      "headers": { "Authorization": "Bearer <token>" }
    }
  }
}
```

## Configuration

Settings come from `appsettings.json`, environment variables and the command line. The full reference is
[docs/04-CONFIGURATION.md](docs/04-CONFIGURATION.md). The ones every deployment decides:

| Setting | Default | Description |
|---------|---------|-------------|
| `Transport` | `stdio` | `stdio` (Development only) or `http` |
| `Authentication:Resource` | — | The server's public https address, ending in `/mcp`. Tokens must be issued for exactly this |
| `Authentication:IdentityProviders:{name}:*` | — | Authority, issuer, algorithms, scope catalog and client claim of each identity provider |
| `Providers:Enabled` | — | The providers this deployment serves. Required outside Development |
| `Providers:{Name}:IdentityProvider` | — | The one identity provider a provider answers to. Required |
| `Limits:Redis` | — | Where limits and used confirmations are kept. Required outside Development |
| `Limits:PerPrincipalPerMinute` | `120` | Requests per caller per minute, across all instances |
| `Confirmation:Key` | — | Signs confirmations. Required if an irreversible tool is enabled |
| `HttpTransport:KnownProxies` or `HttpTransport:KnownNetworks` | — | The proxy that terminates TLS. Required outside Development |
| `HttpTransport:AllowedHosts` | loopback names | The host names clients use. Required on any address that is not loopback |
| `Audit:Path` | `logs/audit` | Where the audit trail is written |

A setting the server does not know, in any section it governs, stops it from starting and is named with the nearest real
one. A setting it would silently ignore is refused rather than trusted.

## Documentation

| Read | For |
|---|---|
| [Usage guide](docs/05-USAGE-GUIDE-BEGINNERS.md) | What the server is and how to run it, from nothing |
| [Configuration](docs/04-CONFIGURATION.md) | Every setting, and a complete deployment |
| [Architecture](docs/01-ARCHITECTURE.md) and its [flowcharts](docs/02-ARCHITECTURE-FLOWCHARTS.md) | How it is built, and how to add a provider |
| [Access and enforcement](docs/09-ACCESS-AND-ENFORCEMENT.md) | Who gets in, what happens on unauthorised use, when a caller is shut off |
| [Audit trail](docs/08-AUDIT-TRAIL.md) and [alert rules](docs/siem/README.md) | What is recorded, how to check it, what raises an alert |
| [Security flowcharts](docs/07-SECURITY-FLOWCHARTS.md) and [roadmap](docs/06-SECURITY-ROADMAP.md) | The security design, built and planned |
| [Testing](docs/03-TESTING-STRATEGY.md) | The two suites, and how to test a provider |
| [Open work](docs/deferred/OPEN-WORK.md) | What is unfinished, and the choices that can still be changed |

## MCP Tools

These are the names the server exposes over MCP; a client calls them exactly as written.
Send `tools/list` to a running server to confirm the set.

### JSONPlaceholder (Fake REST API - Testing/Demo)

| Tool | Description |
|------|-------------|
| `get_blog_post` | Retrieve a blog post (ID 1-100) |
| `create_blog_post` | Create a new blog post (demonstrates POST) |
| `get_post_comments` | View comments on a post |
| `add_post_comment` | Add a comment to a post (demonstrates POST) |
| `get_user_todos` | View a user's todo list |
| `create_user_todo` | Create a new todo item (demonstrates POST) |

### SMHI Forecast

| Tool | Description |
|------|-------------|
| `get_forecast` | Multi-day weather forecast for coordinates in Northern Europe |
| `get_current_weather` | Current conditions snapshot (temperature, wind, humidity, etc.) |
| `get_forecast_model_info` | When the forecast model was last updated |

### SMHI Observations

| Tool | Description |
|------|-------------|
| `get_recent_temperature` | Last 24h of actual temperature readings from nearest station |
| `get_temperature_history` | ~4 months of daily temperature summaries |
| `get_precipitation_history` | ~4 months of daily precipitation totals |
| `get_monthly_climate` | One month of the year across every archived year, from SMHI's corrected archive |

### MCP Resources

| URI | Description |
|-----|-------------|
| `smhi://weather-symbols` | Weather symbol code reference (1-27) |
| `smhi://coverage-area` | Geographic coverage boundaries and example coordinates |

### MCP Prompts

| Prompt | Description |
|--------|-------------|
| `forecast_briefing` | Structured weather briefing template with current conditions + outlook |

## Creating Your Own Provider

The parts of a provider are described in
[the architecture guide](docs/01-ARCHITECTURE.md#4-provider-layer-api-integration-logic), and the steps are drawn in
[the flowcharts](docs/02-ARCHITECTURE-FLOWCHARTS.md#8-adding-a-new-provider).

1. Create a folder under `Providers/YourApi/`
2. Add these files following the JsonPlaceholder or SMHI pattern:
   - `YourApiConfig.cs` — strongly-typed config record
   - `YourApiClient.cs` — typed HTTP client with input validation
   - `YourApiTools.cs` — a **static** `[McpServerToolType]` class with tool methods (resources and prompts likewise)
   - `YourApiServiceRegistration.cs` — `AddYourApiProvider()` extension method
   - `YourApiModule.cs` — an `IProviderModule`: the provider's name, its types, and its **policy** — a scope, risk class and per-caller limit for every tool, a scope for every resource and prompt, and the hosts it may call
3. List the module in `Providers/BuiltInProviders.cs`
4. Add config, and name the provider in `Providers:Enabled`:
   ```json
   "Providers": {
     "Enabled": [ "Smhi", "SmhiObs", "YourApi" ],
     "YourApi": {
       "BaseUrl": "https://api.example.com",
       "UserAgent": "McpServerTemplate/1.0",
       "IdentityProvider": "corp"
     }
   }
   ```

Nothing is found by scanning the assembly: a class no module names is not served. A tool without a policy, a policy without a tool, a scope the provider's identity provider cannot issue, or a `BaseUrl` outside the policy's hosts stops the server from starting, with a message saying what to fix.

A provider registers its own services and nothing of the server's: its own types, its HTTP client's plumbing, and options
over those. Anything else stops the server, naming the provider and the type. The full rule is in
[the architecture guide](docs/01-ARCHITECTURE.md#adding-a-new-provider).

## Troubleshooting

| Problem | Solution |
|---------|----------|
| Server exits with code 78 | A configuration problem. The reason is on the server's output (stderr, or the container's log), as `MCP Server cannot start: …`; a refusal made before the log files open is not in them. In stdio mode the usual cause is a missing `ASPNETCORE_ENVIRONMENT=Development`. An unknown setting is named with the nearest real key. |
| `401 Unauthorized` in HTTP mode | Present a bearer token from a configured identity provider, issued for exactly the audience in `Authentication:Resource`. |
| `429 Too Many Requests` | The per-address HTTP limit (60 per minute). Behind the documented nginx, a `429` with an HTML body is nginx's own limit. |
| `excess_rate_limit_exceeded` from a tool | Your per-caller limit (`caller-rate`, from `Limits:PerPrincipalPerMinute`) or the tool's own (`tool-rate`, in its provider's policy). Wait a minute. |
| Upstream API errors / timeouts | Check your network connection. The circuit breaker will auto-recover after 15 s. See logs for details. |
| `BaseUrl … must be an absolute HTTPS address` at startup | Provider `BaseUrl` values in config must use `https://`. HTTP is not allowed for security. |
| No tools showing up in client | A caller sees only the tools whose scope it holds, from providers bound to its identity provider. Check the token's scopes (or `Development:DevPrincipal:Scopes`) and `Providers:Enabled`. |

## License

This project is licensed under the [MIT License](LICENSE).
