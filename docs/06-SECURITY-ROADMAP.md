# Security Roadmap

**First written:** 2026-09-15 · **Brought up to date:** 2026-12-22 · **Target:** an MCP server that one team or a whole
organisation can run in a security-sensitive environment

Every call comes from a verified caller. Every provider works inside an allowance the server enforces. Every decision
is on record. A caller who breaks the rules loses access, on every instance, until it is safe to let them back.

Two principles hold throughout:

- **The frame enforces, not the provider.** A provider cannot opt out, and one that tries stops the server at startup.
- **A control counts when a test proves it.** Each control below names its proof. What code cannot do has a named owner
  in [§7](#7-out-of-scope-owned-elsewhere).

This document is the plan and the design. The rules for refusing callers and shutting them off are in
[Access and enforcement](09-ACCESS-AND-ENFORCEMENT.md). The audit trail is in [The audit trail](08-AUDIT-TRAIL.md).

## Where it stands

| Phase | What it gives | State |
|---|---|---|
| 0 Foundation | A build, tests and startup that can be trusted | Built |
| 1 Identity | A verified caller on every request | Built |
| 2 Incoming half | Scope, risk, limits, arguments and confirmation checked on every request | Built |
| 2 Outgoing half | Providers can only call the hosts they declared | **Not built. Next** |
| 3 Audit | Every decision on a chained trail, before it takes effect | Built. Four additions planned |
| 4 Enforcement | Strikes, slowing down, suspension, revocation | **Not built. After the outgoing half** |
| 5 Tool lock and supply chain | What is served is what was reviewed | Not built, apart from locked packages and package audit |
| 6 Deployment | Least privilege, and the network enforcing the same rules | The image runs without root and without a shell. The rest is not built |
| 7 Verification | Evidence for every requirement | Not started |

"Built" means written, tested and merged. Phases 0 and 1 were also verified by a second reader. The incoming half and the
audit trail have only the tests that were written with them: see [Open work](deferred/OPEN-WORK.md).

**The order from here.** The outgoing half comes before Phase 4, because two of its refusals carry strikes and because
an unguarded outbound call is the largest hole left. Phase 4 comes before the tool lock, because today a caller who
keeps breaking rules keeps their access.

---

## 1. The nine invariants

What the finished server guarantees, and whether it does today.

| # | Invariant | Holds today |
|---|-----------|-------------|
| I1 | **No identity, no service.** Every request to the MCP endpoint carries a verified caller (`sub`, client, `jti`). stdio runs only in `Development`, with a made-up caller, and refuses to start anywhere else. | Yes |
| I2 | **Deny by default.** A tool, resource or prompt with no policy stops the server. So does a scope that is not in the catalog. A provider not in `Providers:Enabled` is never loaded. | Yes |
| I3 | **Provider code never reaches the network directly.** Outbound calls go through a client the frame owns and guards. Creating an `HttpClient` or a process inside a provider fails the build. | **No.** P2.6, P2.7, P2.10 |
| I4 | **Inbound tokens never leave the process.** An outbound call that carries the inbound token is stopped. | **No.** No provider forwards one; nothing would stop one that did. P2.6 |
| I5 | **Every decision is audited.** Allowed and refused alike, with caller, target, rule and trace id, on a chained trail and in the monitoring system. | Yes for requests. Outbound calls: P2.6, P3.8 |
| I6 | **Violations have automatic consequences.** Strikes add up per caller; thresholds slow, suspend, then hold for revocation. A suspension takes effect from the next request on every instance. | **No.** Phase 4 |
| I7 | **Fail closed.** When the limit store, the shut-off list or the trail is unavailable, the server refuses. Requests that change nothing may be served without the trail, only if `Audit:ReadWhenUnavailable` says so. | Yes for limits and trail. The shut-off list: P4.3 |
| I8 | **Nothing secret in the repository or the logs.** Secrets come from a vault or `dotnet user-secrets`. Logs carry a hash of the token's id, never the token. | Yes. Vault mounting in deployment: P6.3 |
| I9 | **One trust domain per provider.** A provider is bound to exactly one identity provider. A caller from another can neither list nor use what it offers, and is not told it exists. | Yes. The administrative plane: P4.7 |

---

## 2. Requirement register

The ids are used throughout this document.

### 2.1 MCP specification 2026-07-28 (normative MUST/SHOULD)

| ID | Requirement |
|----|-------------|
| SPEC-01 | The server is an OAuth 2.1 resource server. It publishes Protected Resource Metadata (RFC 9728) and answers unauthenticated requests with `401` and `WWW-Authenticate: Bearer resource_metadata="…"`. |
| SPEC-02 | The server MUST NOT accept tokens not issued for it. Validate the `aud` claim against the server's canonical resource URI (RFC 8707 resource indicators). |
| SPEC-03 | Token passthrough is forbidden. The server MUST NOT forward an inbound token to an upstream API. If an upstream needs the user's identity, use token exchange (RFC 8693). |
| SPEC-04 | The protocol is stateless. No session identifiers. Any state handle the server mints is random, expiring, and bound server-side to the verified `sub`. Possession of a handle is not authentication. |
| SPEC-05 | Minimize scopes. No wildcard or omnibus scopes. Signal step-up through `WWW-Authenticate` scope challenges. Log scope elevation events with correlation IDs. |
| SPEC-06 | HTTPS for all OAuth-related URLs in production; loopback `http://` only in development. |
| SPEC-07 | Streamable HTTP servers validate the `Origin` header (DNS rebinding). Local servers use stdio or require an authorization token; HTTP binds to loopback unless deployment requires otherwise. |
| SPEC-08 | Server-side request forgery controls: reject private, loopback, and link-local address ranges; do not follow redirects blindly; enforce HTTPS; pin DNS resolution between check and use. (The specification addresses OAuth discovery fetches; the OWASP cheat sheet extends the same controls to tool egress, and this roadmap applies them to all provider traffic.) |

### 2.2 OWASP MCP Top 10 (2025, beta)

| ID | Risk |
|----|------|
| MCP01 | Token mismanagement and secret exposure |
| MCP02 | Privilege escalation via scope creep |
| MCP03 | Tool poisoning |
| MCP04 | Software supply chain attacks and dependency tampering |
| MCP05 | Command injection and execution |
| MCP06 | Prompt injection via contextual payloads |
| MCP07 | Insufficient authentication and authorization |
| MCP08 | Lack of audit and telemetry |
| MCP09 | Shadow MCP servers |
| MCP10 | Context injection and over-sharing |

### 2.3 OWASP MCP Security Cheat Sheet

| ID | Recommendation |
|----|----------------|
| CS-01 | Strict JSON Schema for tool input: `additionalProperties: false`, anchored `pattern` constraints, bounded lengths. |
| CS-02 | Sanitize tool output before it re-enters model context: strip instruction-like tags, alert on imperative patterns, return structured data rather than raw markup. |
| CS-03 | Pin tool definitions with a cryptographic hash at discovery; refuse or alert when they change. |
| CS-04 | Treat each server (here: each provider) as an independent trust domain. |
| CS-05 | Rate limits, quotas, and timeouts per user or tenant. |
| CS-06 | Log full invocation parameters (redacted), user context, timestamps, source and destination; feed a SIEM; alert on new tools per user and abnormal call frequency. |
| CS-07 | Sandbox: containerized, non-root, restricted file system, default-deny egress. |
| CS-08 | Human-in-the-loop for destructive, financial, or data-sharing operations; never auto-approve. |
| CS-09 | Bind to loopback where possible; validate the `Host` header on every request. |
| CS-10 | Secrets in a vault or OS keychain, never in environment variables committed to manifests or in logs. |
| CS-11 | Secure state handles: cryptographically random, bound to the user (same as SPEC-04). |
| CS-12 | Message-level signing with nonces. **Not adopted** — see §7. |

### 2.4 OWASP Top 10 for Agentic Applications (2026) — server-relevant subset

| ID | Risk | Server-side reading |
|----|------|---------------------|
| ASI01 | Agent goal hijack | Hostile instructions arriving through tool output (→ CS-02) |
| ASI02 | Tool misuse and exploitation | Legitimate tools driven outside their intended envelope (→ per-tool policy, quotas, argument guard) |
| ASI03 | Identity and privilege abuse | Inherited or escalated credentials (→ per-principal identity, no passthrough, no service-account fallback) |
| ASI04 | Agentic supply chain | (→ MCP04) |
| ASI06 | Memory and context poisoning | (→ MCP10, CS-02) |
| ASI08 | Cascading failures | Upstream failure amplified through retries (→ circuit breakers, fail-closed rules) |
| ASI10 | Rogue agents | A compromised caller that looks legitimate (→ strikes, suspension, revocation) |

### 2.5 OWASP Logging Vocabulary

| ID | Requirement |
|----|-------------|
| LOG-01 | Use the standard event names: `authn_token_revoked`, `authn_token_reuse`, `authz_fail`, `authz_admin`, `excess_rate_limit_exceeded`, `input_validation_fail`, `malicious_extraneous`, `malicious_cors`, `mcp_prompt_injection`, `mcp_resource_exhaustion`, `mcp_tool_poisoning`, `sys_startup`, `sys_shutdown`, `sys_crash`. Project extensions are documented in §3.5. |
| LOG-02 | Every event carries `datetime` (ISO 8601, UTC), `appid`, `event`, `level`, `description`, `source_ip`, `hostname`, `request_uri`, `request_method`, `useragent`. No secrets or PII. |

### 2.6 Owner goals

| ID | Goal |
|----|------|
| GOAL-01 | Audit logging attributable to each caller |
| GOAL-02 | Rate limiting per caller, per tool, and per provider |
| GOAL-03 | Automatic suspension and token revocation on guardrail violations |
| GOAL-04 | Per-provider allowances enforced by the framework, not by convention |
| GOAL-05 | Support for more than one identity provider, each validated by its own scheme |
| GOAL-06 | Each provider is bound to exactly one identity provider; principals from any other identity provider can neither list nor call its tools |

### 2.7 Defects from the review of 2026-09-14

DEF-01 to DEF-14 were found before Phase 0. Thirteen are fixed, or the code they lived in is gone. **DEF-12 is open:** an
upstream's answer is read into memory whole and measured afterwards, and `JsonPlaceholder` does not measure it at all. The
climate archive is the exception; it is stopped while it is read. P2.8 closes it.

---

## 3. Target architecture

### 3.1 Request pipeline

The order is a security control. What can refuse cheaply runs before what is expensive, and the audit step is outermost
so that every refusal is recorded. Dashed boxes are not built.

```mermaid
flowchart TB
    subgraph HTTP["HTTP layer"]
        A["Forwarded headers<br/>trusted proxies only"] --> AH["Audit: HTTP facts"]
        AH --> B["HSTS · HTTPS"]
        B --> C["Host allowlist"]
        C --> CO["CORS"]
        CO --> E["Per-address limit"]
        E --> D["Origin guard"]
        D --> F["Bearer token<br/>one scheme per identity provider"]
        F --> DL["Shut-off list<br/>caller · token"]
        DL --> G["Signed-in caller required"]
    end
    subgraph MCP["The frame"]
        G --> I["Audit step (outermost)"]
        I --> J0["Request kinds the frame governs"]
        J0 --> J["Request gate<br/>exists · trust domain · scope · token age<br/>confirmation · limits · arguments"]
        J --> R["Record written"]
        R --> L["Tool, resource or prompt"]
        L --> K["Output cap"]
        K --> K2["Output guard<br/>instructions in content"]
    end
    subgraph EGRESS["Outbound"]
        L --> M["Egress guard<br/>host · method · scheme · token leak"]
        M --> N["Timeouts · retries · circuit breaker"]
        N --> O["Vetted connection<br/>no redirects · no private addresses"]
        O --> P["Upstream API"]
    end
    classDef planned stroke-dasharray: 5 5
    class DL,K2,M,O planned
```

In stdio mode (Development only) the HTTP layer is replaced by a made-up caller. The rest is the same.

### 3.2 Policy model

Each provider declares one `ProviderPolicy`. The frame enforces it; provider code cannot change it at runtime.

```csharp
public sealed record ToolPolicy(
    string Scope,                     // in the catalog of the provider's identity provider
    RiskClass Risk,                   // Read, Write or Irreversible
    int PerPrincipalPerMinute,
    int MaxOutputBytes = 32_768,
    int MaxStringArgLength = 512,
    bool Idempotent = false,
    IReadOnlyList<string>? SensitiveArgs = null);   // redacted on the audit trail

public sealed record ResourcePolicy(string Scope);
public sealed record PromptPolicy(string Scope);

public sealed record EgressPolicy(
    IReadOnlyList<string> Hosts,      // exact names: no wildcards, no addresses
    IReadOnlyList<HttpMethod> Methods,
    long MaxResponseBytes,
    TimeSpan AttemptTimeout,
    int MaxRetryAttempts,
    TimeSpan TotalTimeout,
    int MaxConcurrentUpstreamCalls,
    int DailyCallBudget);
```

**Of `EgressPolicy`, only the timeouts and retries take effect today.** `Hosts`, `Methods`, `MaxResponseBytes`,
`MaxConcurrentUpstreamCalls` and `DailyCallBudget` are checked for sense at startup and not enforced on a call. That is
the outgoing half of Phase 2.

At startup the server stops with exit code 78 unless:

- every tool, resource and prompt has exactly one policy, and every policy names something that exists;
- every provider is bound to exactly one configured identity provider;
- every scope is in that identity provider's catalog, and none contains `*`;
- `Authentication:AdminIdentityProvider`, when set, names an identity provider whose catalog has `mcp:admin`;
- every egress host is a full domain name, and the total timeout has room for the attempts;
- a tool's annotations match its risk class;
- every provider registers only what is its own, and the installed checks are the frame's own;
- every setting in a governed section is one the server reads.

The reason is written as `MCP Server cannot start: {reason}` on the process's error output.
[The configuration guide](04-CONFIGURATION.md) lists the refusals.

### 3.3 Risk classes and their gates

| Risk | Before it runs | Annotations | A shut-off bites within |
|------|----------------|-------------|--------------------------|
| Read | Valid token, trust domain, scope, limits, arguments. *Planned: not shut off* | `readOnlyHint: true` | Today: the token's lifetime. Phase 4: the next request |
| Write | As Read, and the token was issued within 5 minutes | `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint` per tool | Today: 5 minutes. Phase 4: the next request |
| Irreversible | As Write, but issued within 60 seconds, and confirmed by a round-trip ([§3.4](#34-server-enforced-confirmation-for-irreversible-tools)) | `destructiveHint: true` | Today: 60 seconds. Phase 4: the next request |

Asking the identity provider whether a token still holds (introspection, RFC 7662) comes with the adapters in P4.5. It
catches what this server cannot know: an account closed at the identity provider.

### 3.4 Server-enforced confirmation for Irreversible tools

The server cannot control how a client shows an approval, but it can refuse to act without one. The first call to an
Irreversible tool runs nothing: the client is asked to confirm, and must return a statement the server signed (HMAC)
over the caller, the tool, a hash of the arguments and the time. The statement is valid for 120 seconds and works once;
its id is claimed in the shared store. A client that cannot ask its user is refused.

*Built.* No shipped tool is Irreversible, so a test-only tool carries the proof.

### 3.5 Audit event

One record per decision, in the OWASP vocabulary, with fields for MCP. Its shape, the events and the hash chain are in
[The audit trail](08-AUDIT-TRAIL.md).

Names this project adds, because the OWASP vocabulary has none that fits:

- in use: `mcp_tool_call`, `mcp_tool_denied`, `mcp_tool_confirmed`, `mcp_confirmation_required`, `mcp_request`,
  `mcp_resource_read`, `mcp_prompt_get`, `sys_availability`;
- waiting for their phase: `mcp_egress_denied`, `mcp_revocation_failed`;
- proposed with Phase 4: `mcp_caller_throttled`.

### 3.6 Rate-limit layers

| Layer | Key | Limit | Protects | State |
|-------|-----|-------|----------|-------|
| L1 | Source address | 60 a minute, before sign-in | Token validation, from floods | Built |
| L2 | `{idp}:{sub}` | `Limits:PerPrincipalPerMinute`, 120 unless set | One caller's total | Built |
| L3 | `{idp}:{sub}` and tool | From the tool's policy | Loops on one tool | Built |
| L4 | Provider | Calls at once, and calls a day | The upstream, and the bill | Not built: P2.9 |

L2 to L4 live in Redis, so they hold across instances. An in-memory version runs in `Development` only.

### 3.7 Violations and consequences

The weights, the thresholds and who may let a caller back in are stated once, in
[Access and enforcement](09-ACCESS-AND-ENFORCEMENT.md#what-happens-on-unauthorised-use). In short: strikes per
`{idp}:{sub}` over ten minutes; 3 slows the caller, 6 suspends for 30 minutes, 10 holds until a person decides.

Two rules keep it fair. A suspension ends by itself, and permanent revocation takes a person or a hard signal.
Instructions found in an upstream's content never count against the caller, because it is not the caller's act.

### 3.8 Identity providers and trust domains

The server accepts tokens from several identity providers, and each provider is bound to exactly one of them, in
configuration (`Providers:{Name}:IdentityProvider`).

- **One scheme per identity provider**, with its own authority, issuer, keys, algorithms and claim names. A routing
  scheme reads the token's issuer without trusting it and hands the token to that issuer's scheme, which validates it in
  full. An issuer that is not configured is refused before any key is fetched.
- **One shape for every caller**: identity provider, subject, client, token id, scopes, time of issue. The key
  everywhere is `{idp}:{sub}`, so the same `sub` at two identity providers is two callers. The frame alone names the
  trust domain; a token's own claim by that name is removed.
- **The binding is checked twice**: lists show only what the caller may use, and every use is checked again before the
  scope is.
- **One resource, several authorization servers.** The metadata document lists every configured identity provider. The
  resource URI and the audience are the same for all.
- **The administrative plane is bound too.** `mcp:admin` counts only from the identity provider
  `Authentication:AdminIdentityProvider` names.
- **Revocation goes to the caller's own identity provider.** A breach of one is contained to the providers bound to it.

---

## 4. Phases

Work-item ids are kept from the first version, because code and tests cite them. Items added on 2026-12-22 say so.

### Phase 0: Foundation. Built

.NET 10 with warnings as errors; ModelContextProtocol SDK 2.2.0; stdio without a listening socket; exit codes that mean
something (70 for a crash, 78 for a configuration error); health endpoints; CI with locked restore, package audit and a
secret scan. (P0.1–P0.10)

### Phase 1: Identity. Built

| Item | As built |
|---|---|
| P1.1 | One bearer scheme per identity provider: pinned authority and issuer, exact audience, lifetime, signature, 30 s clock difference, algorithms from RS256, PS256, ES256. `sub`, `jti`, `iat` and the configured client claim are required |
| P1.2 | Protected-resource metadata at `/.well-known/oauth-protected-resource/mcp`, and the challenge that points to it |
| P1.3 | The endpoint requires a signed-in caller; every tool, resource and prompt type carries `[Authorize]` as a second layer |
| P1.4 | Stateless transport, no session ids |
| P1.5 | `HttpTransport:AllowedHosts` holds exact names; a foreign `Origin` is refused |
| P1.6 | A trusted proxy is required in every environment but Development, and Development binds to loopback only. TLS in the server itself moved to P6.4 (2026-09-20) |
| P1.7 | The shared key every client once used is gone. The per-address limit runs before sign-in |
| P1.8 | A scope catalog per identity provider. A missing scope is named to the caller |
| P1.9 | The made-up stdio caller, in Development only |
| P1.10 | Issuer routing; tokens over 8,192 characters refused unread |

### Phase 2, incoming half. Built

| Item | As built |
|---|---|
| P2.1, P2.2 | Policies per provider, checked at startup |
| P2.3, P2.4 | One gate in front of tools, resources, prompts and completions; each refusal has its own rule. Only the request kinds the frame governs are admitted |
| P2.5 | Confirmation for Irreversible tools, usable once |
| P2.11 | A provider may register only its own types and the plumbing its client needs. One shared memory cache, owned by the frame |
| P2.12 | Tool annotations derived from the risk class |
| P2.13 | The three providers are modules bound by configuration. `JsonPlaceholder` is a demo and is left out of Production |

Where a caller from another trust domain asks for something, the answer is the one for something that does not exist
(owner's decision, 2026-09-29). An answer over its cap is withheld, not cut.

### Phase 2, outgoing half. Next

**Goal.** A provider can call the hosts it declared, with the methods it declared, and nothing else. Every outbound call
is on record.

**Satisfies.** SPEC-03, SPEC-08, CS-05, MCP02, MCP05, MCP10, ASI02, ASI08, GOAL-02, GOAL-04, I3, I4.

**Work.**

- P2.6 **Egress guard**, outermost on every provider's client and owned by the frame: the host is one of `Hosts`
  exactly, the scheme is `https`, the method is in `Methods`, the URL has no user information, and no header carries the
  inbound token. A breach stops the call and is recorded as `mcp_egress_denied` with the host and method.
- P2.7 **Vetted connection**: no automatic redirects, TLS 1.2 or later, certificates always validated, connections
  renewed every 5 minutes. The name is resolved, every address is checked, and the connection goes to the address that
  was checked. Refused: every range that is not public, among them `0.0.0.0/8`, `10/8`, `100.64/10`, `127/8`,
  `169.254/16`, `172.16/12`, `192.0.0.0/24`, `192.168/16`, `198.18/15`, multicast and reserved, `::`, `::1`, `fc00::/7`,
  `fe80::/10`, and all of these written as IPv6 (`::ffff:0:0/96`, `64:ff9b::/96`).
- P2.8 **Response cap** from the policy: refused when the declared length is over it, and stopped at the first byte over
  it when no length was declared. The time limit covers reading the body.
- P2.9 **Resilience from the policy**: retries only for calls that are safe to repeat; calls at once and calls a day per
  provider, counted in Redis and refused as `mcp_resource_exhaustion`.
- P2.10 **Build-time bans** inside `Providers/`: creating an `HttpClient`, `WebClient`, starting a process, reading
  environment variables. Each message names what to use instead.

**Known defects this closes.** A `POST` is retried up to three times when the upstream answers 500. A redirect is
followed to another host. Reading a body can outlast the timeouts. A hostile
or broken upstream can fill the server's memory, because answers are read whole before they are measured (DEF-12); the
caps in code and policy also differ (Smhi: 1 MB and 4 MB; SmhiObs: 5 MB and 8 MB). One provider can reach another's outbound client through the shared
client plumbing.

**To settle when it is drawn.** Whether the guard also covers the server's own calls to identity providers and to the
collector, whose addresses can be private. The proposal: they are not provider traffic, keep their own clients, and are
held to `https` and no redirects.

**Exit criteria (all are tests).**

- Refused, each on its own: a host that is not declared, `http://`, an undeclared method, a redirect, a name that
  resolves to `169.254.169.254`, `10.0.0.1`, `127.0.0.1`, `100.64.0.1` or `::ffff:10.0.0.1`, and a name that changes
  address between the check and the connection.
- An answer of one byte over the cap stops there, with peak memory under twice the cap.
- An outbound call carrying the inbound token is stopped and recorded.
- A `POST` that fails is sent once.
- The daily budget and the calls at once hold across two instances.
- `new HttpClient()` inside `Providers/` fails the build.
- One provider cannot change or resolve another's client.
- Every outbound call, allowed or refused, leaves a record (with P3.8).

### Phase 3: Audit. Built, with additions

| Item | As built |
|---|---|
| P3.1 | Chained JSON-lines files, one per instance per day, and a copy to a collector over OTLP |
| P3.2 | `--verify-audit` walks a chain and names the first line that breaks it |
| P3.3 | Declared arguments and anything shaped like a credential redacted; long values cut and hashed |
| P3.4 | W3C trace ids accepted and passed on; every record carries one |
| P3.5 | The ordinary log holds no arguments and no tokens |
| P3.6 | No record, no action: changes are refused, the rest follows `Audit:ReadWhenUnavailable` |
| P3.7 | Five alert rules in [siem/alerts](siem/README.md) |

**Goal of the additions (2026-12-22).** The trail answers every question an investigator asks, without the ordinary log.

- P3.8 **A completion record per tool call**: how it ended, how long it took, and each outbound call with host, method,
  status and size. The admission record stays and is still written first. *Added 2026-12-22.*
- P3.9 **Requests with no token, and for a host the server does not answer for**, recorded once per address per minute,
  as the per-address limit already is. *Added 2026-12-22.*
- P3.10 **The files protected against the machine they are on**: readable by the server's user alone, and a decision on
  keying the chain so that a rewritten file is found without the collector's copy. *Added 2026-12-22.*
- P3.11 **An alert for a burst of refused tokens**, by address. Today only refusals after sign-in raise one. *Added
  2026-12-22.*
- P3.12 **The trail proven on the shipped image**: one record per call with a real token, the file's owner and mode, the
  last records on shutdown, and a read-only disk refusing a change. *Added 2026-12-22.*

**Exit criteria.** Each addition has a test that fails without it. A call that fails upstream, one that times out and
one that is cancelled each leave a completion record that says so. A server that stops between the two records shows an
admission with no completion.

### Phase 4: Enforcement

**Goal.** A caller who breaks the rules loses access automatically, on every instance, with safeguards against
punishing anyone for content an upstream returned.

**Satisfies.** GOAL-03, MCP01, MCP02, MCP06, CS-02, ASI01, ASI10, I6, I7.

**The rules are in [Access and enforcement](09-ACCESS-AND-ENFORCEMENT.md). This is the work.**

- P4.1 **Strike engine**: reads each refusal as it is recorded and adds its weight to a ten-minute window per
  `{idp}:{sub}` in Redis.
- P4.2 **Consequences**: slow down, suspend, hold for review, each with its own record and an alert, in force before the
  request that caused it is answered.
- P4.3 **Shut-off list** in Redis, for callers and for single tokens, kept at least as long as a token can live. Read
  when the token is validated and again in the request gate, never cached. Unreachable means refused.
- P4.4 **Revocation adapters**, one per identity provider, that revoke the **grant or refresh token**; revoking an access
  token alone changes nothing. Each is proven against a real tenant: Microsoft Entra ID (`revokeSignInSessions` through
  Microsoft Graph), Keycloak (the realm's user logout), Auth0 (its grants endpoint), and RFC 7009 only where this server
  is itself the client that got the token. A failure is retried with growing pauses; the hold stays, and
  `mcp_revocation_failed` is raised.
- P4.5 **Introspection** for Write (no older than 60 s) and Irreversible (every request), where the identity provider
  offers it. Where it does not, the token-age rules of today stay in force and the evidence says so.
- P4.6 **Output guard**: instruction-like tags stripped from tool output, and instruction patterns recorded as
  `mcp_prompt_injection`. They count against the provider's health and never the caller's. Each strike record carries the
  hash of the tool output that came before it, so an investigator can tell a steered agent from a hostile one.
- P4.7 **Administrative endpoints** under `/admin`, for `mcp:admin` from the one named identity provider: suspend a
  caller, shut off a token, reinstate, revoke, read strikes. Every call is recorded as `authz_admin` with a reason.
  That identity provider is a realm for administrators alone (D10): a provider bound to it stops the server at startup.
- P4.8 **Revocation drill**: two instances, one Redis, two identity providers, a scripted attacker at each. It measures
  the time from the decision to the first refused request, per risk class.
- P4.9 **Every signed-in request counts** against the caller's limit: refused ones and lists too. *Added 2026-12-22.*
- P4.10 **A weight for every rule**, checked at startup, and the `confirmation` rule split into a mistake and an attempt.
  *Added 2026-12-22.*
- P4.11 **A maximum token lifetime of 15 minutes**: a token issued for longer is refused, whatever the identity provider
  allows. Without it the shut-off list has no safe length. *Added 2026-12-22; the owner set the 15 minutes that day.*
- P4.12 **Shutting off a client application** by its `client_id`, for all its users. *Added 2026-12-22, awaiting the
  owner's word.*

**Exit criteria (all are tests).**

- The scripted attacker is slowed at 3 strikes, suspended at 6 and held at 10. Each step leaves its record.
- A suspended caller's valid token is refused on the next request, on both instances, lists included.
- Suspending `sub` X at identity provider A leaves `sub` X at B alone, and a revocation goes to A's adapter only.
- A client that retries while suspended stays suspended and is never held for review because of it.
- Nothing is revoked at 10 strikes until an administrator says so. A revoked caller's token raises `authn_token_reuse`.
- A failing identity provider leaves the hold in force and raises `mcp_revocation_failed`.
- Instructions in an upstream's content cost the caller nothing.
- With Redis unreachable, every request is refused.
- Without `mcp:admin`, or with it from another identity provider, `/admin` answers `403`. With it, a reinstated caller
  gets in on the next request, and the act is on record.
- A shut-off token is refused while its caller's other tokens work.
- A rule with no weight stops the server at startup.
- Mistyped arguments, an expired token and a stopped Redis suspend nobody.

**Needs from the owner first:** D8. Strikes, slowing down and suspension can be built without them.

### Phase 5: Tool lock and supply chain

**Goal.** What the server advertises is what was reviewed, and what it runs is what was built.

**Satisfies.** CS-03, MCP03, MCP04, ASI04.

- P5.1 `tools.lock.json`: a hash of each tool's name, title, description, input schema and annotations. A difference at
  startup is recorded as `mcp_tool_poisoning` and stops the server. A command rewrites the file in Development only, and
  a `CODEOWNERS` rule asks for a security reviewer. The hash goes on `sys_startup`.
- P5.2 Lists serve the pinned definitions, so a description changed at runtime never reaches a client.
- P5.3 *Built:* committed lock files, locked restore, package audit as an error, base images pinned by digest.
  *Left:* central package versions, automatic update proposals, a bill of materials (CycloneDX) with every build, an
  image scan, and signed images checked at deployment.

**Exit criteria.** One changed character in a description stops the server. CI fails on a planted vulnerable package, on
a lock file that does not match, and on a planted secret. The bill of materials lists every runtime dependency.

### Phase 6: Deployment

**Goal.** The process runs with the least privilege that works, and the network enforces the same allowance the
application does, so a bug in one layer is caught by the other.

**Satisfies.** CS-07, CS-09, CS-10, SPEC-06, SPEC-07, MCP01, I8.

- P6.1 *Built:* a chiselled image without root or shell. *Left:* a read-only root file system and diagnostics switched
  off (`DOTNET_EnableDiagnostics=0`).
- P6.2 A network egress policy generated from the provider policies by a script here, so the two never drift. It allows
  provider hosts, identity providers, Redis and the collector.
- P6.3 Secrets mounted from the vault as files. No secret in an environment variable in any manifest.
- P6.4 TLS at the ingress behind a trusted proxy, or in the server with a certificate from the vault. The second needs
  two answers first: what "from the vault" means here, and where a certificate's password comes from. Mutual TLS between
  ingress and server where the platform has it.
- P6.5 Probes on the health endpoints, processor and memory limits, a disruption budget. The server stops within 6
  seconds.
- P6.6 Runbooks: the revocation drill, key rotation, checking the chain, and what to do for each CRITICAL event.
- P6.7 A password on Redis in the documented deployment. It holds the limits, and from Phase 4 the shut-off list: whoever
  can write there can let a caller back in. *Added 2026-12-22.*

**Exit criteria.** The container runs without root and cannot write to `/`. With the application's egress guard switched
off in a test build, the network still stops a call to an undeclared host. `docker inspect` shows no secret.

### Phase 7: Verification

**Goal.** Compliance is shown, and stays shown as the code changes.

- P7.1 Each security test names its requirement, and CI writes `docs/COMPLIANCE.md` from the results.
- P7.2 One negative test per requirement; generated inputs for the argument checks and the response cap; Redis, the
  trail and the identity provider's key endpoint each taken away under load.
- P7.3 A threat model (STRIDE over §3.1) reviewed by the security team, and an outside penetration test before go-live.
  Findings become requirements.
- P7.4 The revocation drill runs nightly and publishes the time it took, per risk class.

**Exit criteria.** Every requirement in §2 has a passing test or a named owner in §7. High and critical findings are
closed. `docs/COMPLIANCE.md` is generated, current, and linked from the README.

---

## 5. Compliance matrix

"Proven" means an automated test in this repository shows it, or a step in CI where the row says so. The tests that need
Docker last ran in CI on the push of contract-006 (2026-10-09): see [Open work](deferred/OPEN-WORK.md).

| ID | Control | Proof | State |
|----|---------|-------|-------|
| SPEC-01 | Metadata document and challenge | No token → 401 with the challenge; the document's content | Proven |
| SPEC-02 | Exact audience | Wrong `aud` → 401 | Proven |
| SPEC-03 | Egress guard's token check; token exchange where an upstream needs the user | An outbound call with the inbound token is stopped | P2.6 |
| SPEC-04 | Stateless transport; a confirmation bound to caller, tool and arguments | A confirmation for other arguments is refused | Proven |
| SPEC-05 | Scope catalogs; the missing scope named; elevation recorded | A missing scope is refused, named and recorded | Proven. The caller is told in the tool's error, not in a `WWW-Authenticate` header |
| SPEC-06 | Trusted proxy required outside Development; TLS there or in the server | No trusted proxy → exit 78 | Proven for the proxy. Own TLS: P6.4 |
| SPEC-07 | Origin guard; host allowlist; stdio in Development only | Foreign origin → 403; stdio elsewhere → 78 | Proven |
| SPEC-08 | Vetted connection; no redirects; `https` only | Metadata address refused; redirect not followed | P2.7 |
| MCP01 | No secrets in the repository; hashed token ids; vault | CI scans every push for secrets; redaction tests | Redaction proven. The scan runs, and has not been tried against a planted secret. Vault: P6.3. Token lifetime: P4.11 |
| MCP02 | Catalog scopes; a scope per tool; startup checks | Unknown scope → 78; a hidden tool is refused | Proven |
| MCP03 | Tool lock; pinned definitions | A changed description → 78 | P5.1, P5.2 |
| MCP04 | Lock files; package audit; bill of materials; signed images | CI restores from the lock files and fails on a package with a known hole | Proven: in December 2026 the audit stopped the build on two packages with published holes until they were raised. The rest: P5.3 |
| MCP05 | No processes; build-time bans; argument checks | Starting a process fails the build | Arguments proven. Bans: P2.10 |
| MCP06 | Output guard | Planted instructions → event, cleaned answer | P4.6 |
| MCP07 | Bearer tokens; the gate; `[Authorize]` beneath it | Phase 1's refusals | Proven |
| MCP08 | Audit trail; hash chain; export; alerts | Every refusal rule → one record; the chain verifier | Proven for requests. Outbound and outcome: P3.8 |
| MCP09 | Governance ([§7](#7-out-of-scope-owned-elsewhere)) | `sys_startup` with the build's hash helps an inventory | Proven |
| MCP10 | Providers kept apart | Provider A cannot reach B's client | Registration proven. Outbound clients: P2.6 |
| CS-01 | Schema check; unknown arguments refused; lengths and numbers bounded | Extra argument → `malicious_extraneous`; NaN refused | Proven |
| CS-02 | Output guard | As MCP06 | Size cap proven. Content: P4.6 |
| CS-03 | Tool lock | As MCP03 | P5.1 |
| CS-04 | One trust domain per provider | As GOAL-06 | Proven |
| CS-05 | Limits per address, caller, tool and provider | Over the limit → refused; holds across instances | L1–L3 proven. L4: P2.9 |
| CS-06 | Record fields; alert rules in the repository | Field test; the rules match the records | Proven |
| CS-07 | Image without root; read-only disk; network policy | Tests against the image | No root and no shell proven. The rest: Phase 6 |
| CS-08 | Confirmation for Irreversible tools | No confirmation → refused | Proven |
| CS-09 | Host allowlist; loopback in Development | Wrong host → 400 | Proven |
| CS-10 | Vault-mounted secrets | No secret in the image's environment | Repository proven. Vault: P6.3 |
| CS-11 | A signed, bound, single-use confirmation | As SPEC-04 | Proven |
| CS-12 | Not adopted ([§7](#7-out-of-scope-owned-elsewhere)) | – | – |
| ASI01 | Output guard | As MCP06 | P4.6 |
| ASI02 | Policy per tool, limits, argument checks | Phase 2's refusals | Proven |
| ASI03 | One identity per caller; no passthrough; no shared account to fall back on | Identity tests; the token check | Identity proven. Passthrough: P2.6 |
| ASI04 | As MCP04 | As MCP04 | As MCP04 |
| ASI06 | As MCP10 and CS-02 | As MCP10 and CS-02 | As MCP10 and CS-02 |
| ASI08 | Circuit breaker; fail closed | Redis down → refused | Proven. Unsafe retries: P2.9 |
| ASI10 | Strikes, suspension, revocation | The scripted attacker; the drill | Phase 4 |
| LOG-01 | The vocabulary's event names, from a closed list | Every name is known and has a level | Proven |
| LOG-02 | The required fields | Field test | Proven |
| GOAL-01 | A caller on every record | Every record after sign-in names one | Proven |
| GOAL-02 | Limits per caller, tool and provider | Limit tests | Caller and tool proven. Provider: P2.9 |
| GOAL-03 | Automatic suspension and revocation | The drill measures the time | Phase 4 |
| GOAL-04 | Allowances the frame enforces | Startup checks; egress tests; build failure | Incoming proven. Outgoing: P2.6–P2.10 |
| GOAL-05 | Several identity providers, each with its own scheme | Two at once accepted; unknown issuer → 401 with no key fetched; signed by the other → 401 | Proven |
| GOAL-06 | One identity provider per provider | A caller from B asking for A's tool: hidden, refused, recorded | Proven. The administrative plane: P4.7 |

---

## 6. Decisions

| # | Decision | In force now | State |
|---|----------|--------------|-------|
| D1 | Which identity provider is supported first. It decides how revocation is done, whether introspection exists and how fast a shut-off can be | – | **Decided 2026-12-22: Keycloak.** To be built in P4.4 and P4.5 |
| D2 | Redis for shared limits and the shut-off list | Required outside Development | Settled. Valkey since 2026-12-22, which speaks the same protocol and is open source |
| D3 | Token age per risk class | Write 5 minutes, Irreversible 60 seconds. Read has no bound | Settled for Write and Irreversible. The maximum lifetime of any token is 15 minutes, decided 2026-12-22, to be built in P4.11 |
| D4 | Keep stdio in Development | Yes | Settled |
| D5 | The demo provider | Kept as `JsonPlaceholder`, left out of Production | Settled |
| D6 | How long the trail is kept, and where the copy goes | 400 days; OTLP | Default in force |
| D7 | Requests that change nothing, when the trail or Redis is down | Refused. A setting for the trail; none for Redis | Default in force |
| D8 | Does permanent revocation on strikes alone need a person | Yes | **Default. Confirm before P4.4** |
| D9 | The public resource URI, which is the audience | Set per deployment. Changing it invalidates every token | Per deployment |
| D10 | Which identity provider owns `mcp:admin`. It decides who can let a caller back in | – | **Decided 2026-12-22: a Keycloak realm of its own**, which holds administrators and no callers. To be built in P4.7 |

The rules proposed on 2026-12-22 for Phase 4 are listed for the owner in
[Access and enforcement](09-ACCESS-AND-ENFORCEMENT.md#decisions-that-are-the-owners).

---

## 7. Out of scope, owned elsewhere

| Item | Reason | Owner |
|------|--------|-------|
| MCP09 shadow servers | An inventory problem, not a property of one server. This server helps: `sys_startup` carries its build's hash to the collector | Governance |
| CS-12 message signing and nonces | Not in the MCP specification. TLS protects the transport, the token names the caller, the audit chain records the decisions. Revisit if the specification adopts it | – |
| How a client shows an approval (CS-08) | The server demands a round-trip. It cannot see whether a person was there | Client vendor |
| The identity provider's own set-up | Scopes, token lifetimes, introspection and revocation rights live in the tenant | Identity team |
| Enforcing the network policy | This repository generates the list; the platform enforces it | Platform team |
| Penetration test | External | Security team |

---

## 8. Sources

- MCP specification, Security Best Practices (2026-07-28): https://modelcontextprotocol.io/docs/2026-07-28/tutorials/security/security_best_practices
- MCP specification, Authorization: https://modelcontextprotocol.io/specification/draft/basic/authorization
- OWASP MCP Top 10: https://owasp.org/www-project-mcp-top-10/
- OWASP MCP Security Cheat Sheet: https://cheatsheetseries.owasp.org/cheatsheets/MCP_Security_Cheat_Sheet.html
- OWASP Logging Vocabulary Cheat Sheet: https://cheatsheetseries.owasp.org/cheatsheets/Logging_Vocabulary_Cheat_Sheet.html
- OWASP, A Practical Guide for Secure MCP Server Development: https://genai.owasp.org/resource/a-practical-guide-for-secure-mcp-server-development/
- OWASP Top 10 for Agentic Applications 2026: https://genai.owasp.org/resource/owasp-top-10-for-agentic-applications-for-2026/
- MCP C# SDK 2.0 announcement (breaking changes, target frameworks, `Stateless` default): https://devblogs.microsoft.com/dotnet/announcing-v20-of-the-official-mcp-csharp-sdk/
- MCP C# SDK, ProtectedMcpServer sample: https://github.com/modelcontextprotocol/csharp-sdk/blob/main/samples/ProtectedMcpServer/Program.cs
- MCP C# SDK, Filters: https://csharp.sdk.modelcontextprotocol.io/v1/concepts/filters.html
- .NET 8 and .NET 9 end of support, 2026-11-10: https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/
- ASP.NET Core, Authorize with a specific scheme (policy schemes and forwarding): https://learn.microsoft.com/aspnet/core/security/authorization/limitingidentitybyscheme
- RFC 7009 (revocation), RFC 7662 (introspection), RFC 8693 (token exchange), RFC 8707 (resource indicators), RFC 9728 (protected resource metadata)
- Token lifetime as revocation SLA (cited in P4.4): https://mojoauth.com/blog/revoking-an-agents-access-mid-task-token-lifetime-design
