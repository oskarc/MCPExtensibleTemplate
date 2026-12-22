# MCP Server Architecture

This server stands between AI assistants and external APIs. It is built around one idea: **every provider works inside a
declared policy that the server enforces**. A caller cannot reach a provider, and a provider cannot reach a caller, except
through that policy.

```
AI assistant (Claude, VS Code, …)
      ↓   MCP, with a bearer token over HTTP, or as the Development principal over stdio
Transport and identity   who is calling
      ↓
The frame                may they, and is it written down
      ↓
MCP protocol             which tool, resource or prompt
      ↓
Provider                 your integration
      ↓
External API
```

The same things are drawn in [02 Architecture flowcharts](02-ARCHITECTURE-FLOWCHARTS.md). What happens to a caller who
breaks a rule is in [09 Access and enforcement](09-ACCESS-AND-ENFORCEMENT.md).

---

## The layers

### 1. Transport and identity

**stdio** is for Development only. The caller is the *Development principal* declared under `Development:DevPrincipal`, and
passes the same checks as anyone else.

**HTTP** is stateless streamable HTTP at `/mcp`, so any instance can serve any request. A request passes, in this order:

1. Forwarded headers, believed only from declared proxies
2. HSTS and HTTPS redirection
3. The host allowlist, which stops DNS rebinding
4. CORS, which denies everything by default
5. The per-address limit, before any token is looked at
6. The health endpoints `/healthz` and `/readyz`, which need no credential
7. The origin guard, which refuses cross-origin browser requests
8. Authentication

**Authentication.** Each identity provider has a JWT bearer scheme of its own. The token's issuer picks the scheme, which
checks signature, issuer, audience, lifetime and algorithm. A token must also carry `sub`, `jti`, `iat` and the client
claim its identity provider is configured with. The caller becomes one shape whatever the identity provider: who issued
the token, its scopes, and the key `{idp}:{sub}` that limits are kept under. A client that is refused finds where to get a
token at `/.well-known/oauth-protected-resource/mcp`.

*Code*: `Program.cs`, `Infrastructure/HttpServerComposition.cs`, `Infrastructure/Identity/`

### 2. The frame

**At startup it refuses to start rather than start open.** It checks that:

- every setting in the sections it governs is one it reads
- every provider in `Providers:Enabled` exists
- no provider removed a registration, or [registered anything it may not](#adding-a-new-provider)
- every served tool, resource and prompt has a policy, and every policy names something served
- every scope is one the provider's identity provider can issue
- every outbound host is an exact domain name, and the provider's `BaseUrl` is one of them
- the request checks installed are the frame's own, with the audit step first and the request-kind gate straight after it
- the audit trail's directory can be written

**On every request**, in this order:

1. **Audit step.** Who, how, and which trace. Every decision below is written to the audit trail before it takes effect, and
   a change whose record cannot be written is refused. See [08 Audit trail](08-AUDIT-TRAIL.md).
2. **Request kind.** Only the kinds the frame governs go further. Anything else is refused.
3. **Signed in.** The request carries a principal the server can attribute.
4. **Known item.** The tool, resource or prompt exists.
5. **Right identity provider.** Its provider answers to the caller's identity provider.
6. **Scope.** The caller holds the scope its policy requires.
7. **Risk gate.** A *Write* tool needs a token issued in the last 5 minutes. An *Irreversible* tool needs one issued in the
   last 60 seconds, and a single-use confirmation tied to its exact arguments.
8. **Limits.** Per caller, and per caller and tool, in sliding one-minute windows in Redis, so they hold on every instance.
9. **Argument shape.** No undeclared argument, values that fit the schema, strings within the policy's length, numbers that
   are numbers.
10. **Output cap**, on the way back. An answer over the policy's size is withheld, not cut short.

A refusal names its rule to the caller and to the log. There is one exception: an item that belongs to another identity
provider is refused in the same words as one that does not exist, so a refusal never confirms what another trust domain
holds. The log keeps the real rule, `idp-binding`.

**What the frame does not do yet.** It does not remember refusals or shut anybody off, and it does not guard or record
outbound calls: hosts, methods and call budgets in a policy are declared, and only the hosts are checked, at startup. See
[the roadmap](06-SECURITY-ROADMAP.md).

*Code*: `Infrastructure/Frame/` (the checks) and `Infrastructure/Audit/` (the trail)

### 3. MCP protocol

Registers the types each enabled provider's module names, and routes admitted calls to them. Nothing is found by scanning
the assembly: a class no module names is not served.

*Code*: `Infrastructure/Frame/GovernedServer.cs`

### 4. Provider layer (API integration logic)

Each provider is a folder under `Providers/`:

| File | What it holds |
|---|---|
| `…Module.cs` | The provider's name, its **policy**, the types that declare its primitives, and the settings it reads |
| `…Tools.cs` | A static class of tools. `…Resources.cs` and `…Prompts.cs` likewise |
| `…ApiClient.cs` | A typed HTTP client that checks its input |
| `…Config.cs` | Its settings |
| `…Formatters.cs` | Turns API answers into short text with units, for a model to read |
| `…ServiceRegistration.cs` | Dependency injection, called from the module |
| `Models/` | The shapes of the API's answers |

The policy is the part that matters for security:

```csharp
public ProviderPolicy Policy { get; } = new(
    "Smhi",
    new EgressPolicy(
        Hosts: ["opendata-download-metfcst.smhi.se"],
        Methods: [HttpMethod.Get],
        MaxResponseBytes: 4 * 1024 * 1024,
        AttemptTimeout: TimeSpan.FromSeconds(10),
        MaxRetryAttempts: 2,
        TotalTimeout: TimeSpan.FromSeconds(35),
        MaxConcurrentUpstreamCalls: 10,
        DailyCallBudget: 10_000),
    Tools: new Dictionary<string, ToolPolicy>
    {
        ["get_forecast"] = new("weather:read", RiskClass.Read, PerPrincipalPerMinute: 30, Idempotent: true),
    },
    Resources: new Dictionary<string, ResourcePolicy> { ["smhi://coverage-area"] = new("weather:read") },
    Prompts: new Dictionary<string, PromptPolicy> { ["forecast_briefing"] = new("weather:read") });
```

`Read`, `Write` or `Irreversible` decides what the risk gate asks for. **Choose by the worst the tool can do, not by what it
usually does.** Name arguments that hold secrets in `SensitiveArgs`, and they are kept out of the audit trail.

**Calls to an upstream** go through a retry, a circuit breaker and timeouts (`Infrastructure/ProviderResilience.cs`). The
timeouts and the number of retries come from the policy. The breaker opens when half of at least five calls fail, and tries
again after 15 seconds.

---

## Adding a new provider

1. Create `Providers/YourApi/` with the files above. The three that come with the server are examples to copy.
2. Write the module. Every tool needs a scope, a risk class and a limit; every resource and prompt a scope; and every host
   it calls must be listed.
3. Mark the tool, resource and prompt classes `[Authorize]`. It is a second lock under the frame's own checks.
4. List the module in `Providers/BuiltInProviders.cs`.
5. Add a `Providers:YourApi` section with `BaseUrl`, `UserAgent` and `IdentityProvider`, and name the provider in
   `Providers:Enabled`.
6. Start the server. If anything is undeclared, has a scope nobody can issue, or points at a host the policy does not
   allow, it refuses to start and says what to fix.
7. [Write its tests](03-TESTING-STRATEGY.md#tests-for-a-new-provider).

**What a provider may register.** `Register` adds the provider's own types (those of its assembly, in its namespace or
below), the HTTP-client and resilience plumbing its client is built from, and options over those. Anything else stops the
server at startup, naming the provider and the type: a logger, a cache, an authentication or hosting service, a type from
another package. So does a provider whose namespace holds another provider's. Logging, options, metrics and the one shared
`IMemoryCache` are laid by the frame before any provider runs: take them as constructor parameters, and register none of
your own. A provider that needs more has it added to the frame's list on purpose, in
`Infrastructure/Frame/FrameIntegrity.cs`.

## Adding a check

A provider cannot add a check of its own: the frame refuses to start with one it did not install. A check for every request
goes in `Infrastructure/Frame/GovernedServer.cs`, through the frame's manifest, so that the startup comparison knows it.
Middleware in front of the MCP endpoint goes in `Infrastructure/HttpServerComposition.cs`.

---

## Where each protection sits

| Protection | Where | What it stops |
|---|---|---|
| TLS at a declared proxy, HSTS, loopback only in Development | Transport | Tokens read on the way |
| Bearer tokens, one scheme per identity provider | Identity | Unknown callers |
| One identity provider per provider | Frame | One identity provider's callers reaching another's tools |
| A scope per tool, resource and prompt | Frame | More access than was given |
| Governed request kinds only | Frame | Reaching something nobody has thought about |
| Fresh tokens and single-use confirmations | Frame | A stolen or old token doing damage |
| Limits per address, caller and tool | Transport and frame | Abuse, and agents in a loop |
| Argument and output checks | Frame | Smuggled arguments, and answers that flood the model |
| Startup checks on what providers register | Frame | A provider switching a check off |
| The audit trail | Frame | Anything happening without a trace |
| Escaped, cut log lines that hold no argument values | Logging | Forged log lines, and secrets in the log |

Not in place yet, each with its item in [the roadmap](06-SECURITY-ROADMAP.md): shutting callers off, the guard on outbound
calls, and pinned tool definitions.
