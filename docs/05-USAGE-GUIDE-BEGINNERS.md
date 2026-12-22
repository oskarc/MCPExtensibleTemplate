# Usage Guide for Beginners

What this server is, how to run it, and what to do when it says no. No previous knowledge is assumed.

## What is this?

An AI assistant cannot look things up in other systems by itself. This server gives it a safe way to.

```
You:     "What's the weather in Stockholm?"
Claude:  uses the tool get_current_weather on this server
Server:  checks that you may, asks SMHI, and answers in plain text
Claude:  "It's 15 °C and cloudy."
```

Five words are used all through these documents:

| Word | What it means |
|---|---|
| **Tool** | One thing the assistant can do, such as `get_forecast` |
| **Provider** | A connection to one outside service, with its tools. This server comes with three: Swedish weather forecasts, Swedish weather observations, and a pretend blog to practise on |
| **Policy** | What a provider's tools may do, and who may use them. The server enforces it |
| **Scope** | A permission, such as `weather:read`. Your sign-in carries the ones you have been given |
| **Token** | The proof of sign-in that a program sends with each request. It stops working after a while |

## Run it on your own machine

### 1. Install what it needs

The **.NET SDK, version 10.0.405**, exactly that one: the repository pins it. Get it from
<https://dotnet.microsoft.com/download/dotnet/10.0>, then check from the repository's folder:

```bash
dotnet --version     # 10.0.405
```

To run the tests you also need **Docker**.

### 2. Start it

The simplest way to run is called **stdio**: the assistant starts the server on your own machine and talks to it directly.
It works only in **Development**, so say that first:

```powershell
cd McpServerTemplate
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run
```

```bash
cd McpServerTemplate
export ASPNETCORE_ENVIRONMENT=Development
dotnet run
```

Look for a line that begins `Frame installed:`. It lists every tool and the scope it needs. You are signed in as `dev-user`,
who has them all.

If the build stops with `NU1901`–`NU1904`, a package it uses has a published vulnerability. The message names the package:
raise it to a fixed version.

### 3. Connect your assistant

For Claude Desktop, open `%APPDATA%\Claude\claude_desktop_config.json` on Windows, or
`~/Library/Application Support/Claude/claude_desktop_config.json` on a Mac, and add:

```json
{
  "mcpServers": {
    "my-mcp": {
      "command": "dotnet",
      "args": ["run", "--project", "/absolute/path/to/McpServerTemplate"],
      "env": { "ASPNETCORE_ENVIRONMENT": "Development" }
    }
  }
}
```

Restart Claude Desktop. For VS Code, put the same in `.vscode/mcp.json`, with `servers` in place of `mcpServers`.

### 4. Try it

Ask: *"Show me blog post 1."* The assistant calls `get_blog_post`, the server checks the call, fetches the post and answers.

## When the server says no

Every refusal names the rule that caused it. These are the common ones:

| You see | What happened | What to do |
|---|---|---|
| `Post ID 99999 is out of range…` | The tool does not accept that value | Use a value it names |
| `excess_rate_limit_exceeded (rule: tool-rate)` | You called one tool too often this minute | Wait a minute |
| `excess_rate_limit_exceeded (rule: caller-rate)` | You made too many requests altogether | Wait a minute |
| `authz_fail (rule: insufficient_scope)` | Your sign-in lacks the scope the tool needs | Ask for it. Trying again changes nothing |
| `authz_fail (rule: token-age)` | Tools that change something need a fresh sign-in, at most 5 minutes old | Sign in again |
| `Unable to reach the … API` | The outside service did not answer, after up to three tries | Try later |
| `401` | No valid token | Sign in |

**Every signed-in request is recorded**: who asked, for what, and whether it was allowed. Today, a caller who keeps breaking the rules is
refused each time, and the people who run the server can be alerted. Shutting such a caller off automatically is planned but
not built. The full rules are in [Access and enforcement](09-ACCESS-AND-ENFORCEMENT.md).

## Run it for others

For more than one person, the server runs over **HTTP**. Then everybody signs in, through an **identity provider**: a sign-in
service such as Keycloak, Entra ID or Auth0.

- **To try it on your machine**, follow
  [Scenario 2 in the configuration guide](04-CONFIGURATION.md#scenario-2-local-testing-http-mode). In Development the server
  answers only on your own machine.
- **To deploy it**, follow [Scenario 3](04-CONFIGURATION.md#scenario-3-production-deployment). A complete Docker Compose
  deployment is under [Setting environment variables](04-CONFIGURATION.md#setting-environment-variables).

A deployment needs four things, and the server will not start without them:

| It needs | Because |
|---|---|
| An identity provider | The server must know who is calling |
| Redis | Nobody should get round a limit by spreading calls over several servers |
| A proxy that handles HTTPS | Tokens must never travel unprotected |
| The host names clients use | A web page must not be able to pose as your server |

## Connect your own service

You write a provider: a folder with a client for your service, its tools, and a policy that says who may do what. The steps
are in [Architecture](01-ARCHITECTURE.md#adding-a-new-provider). If anything is missing from the policy, the server refuses
to start and tells you what.

## Troubleshooting

**The server will not start.** Read the last line it printed. A settings problem ends with exit code 78, and the line names
the setting, even when it is only misspelled. If the port is taken, choose another with `HttpTransport__Port`.

**No tools show up.** Check that `ASPNETCORE_ENVIRONMENT` is `Development`, and restart the assistant. A tool is shown only to
somebody who has its scope: for local use, see `Development:DevPrincipal:Scopes`.

**I keep hitting the limit while testing.** Raise your own with `Limits__PerPrincipalPerMinute`. A single tool's limit is in
its provider's policy.

**I want to see what happened.** The `logs/` folder has one line per tool call, with its name, its time, and the *names* of its
arguments. `logs/audit` has every decision: see [The audit trail](08-AUDIT-TRAIL.md). For more detail in the ordinary log,
set `Serilog__MinimumLevel__Default` to `Debug`. It never shows arguments' values.

## Tool reference

A client calls these names exactly as written.

| Tool | What it does | Scope a caller needs |
|---|---|---|
| `get_blog_post` | Retrieve a blog post by id | `demo:read` |
| `create_blog_post` | Create a blog post | `demo:write` |
| `get_post_comments` | List the comments on a post | `demo:read` |
| `add_post_comment` | Add a comment to a post | `demo:write` |
| `get_user_todos` | List a user's todo items | `demo:read` |
| `create_user_todo` | Create a todo item for a user | `demo:write` |
| `get_current_weather` | Current conditions at a coordinate in Sweden | `weather:read` |
| `get_forecast` | Forecast for a coordinate in Sweden | `weather:read` |
| `get_forecast_model_info` | Metadata about the forecast model | `weather:read` |
| `get_recent_temperature` | Recent temperature readings from the nearest station | `observations:read` |
| `get_temperature_history` | Daily temperature summary, last ~4 months | `observations:read` |
| `get_precipitation_history` | Daily precipitation totals, last ~4 months | `observations:read` |
| `get_monthly_climate` | One month of the year across all archived years | `observations:read` |

The first six are the pretend blog, enabled in Development only. The three that write need a token issued in the last 5
minutes.
