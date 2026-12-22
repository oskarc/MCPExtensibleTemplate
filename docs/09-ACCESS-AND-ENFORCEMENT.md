# Access and Enforcement Rules

Who gets in, what is refused, when a caller or a token is shut off, and what is written down about it. This is the one
place these rules are stated. Other documents link here.

Every rule carries a mark:

- **Built**: the server does this today.
- **Planned**: agreed in the [roadmap](06-SECURITY-ROADMAP.md), not built. The phase is named.
- **Proposed**: added or changed when this document was written (2026-12-22). It needs the owner's word before it is
  built. The list is under [Decisions](#decisions-that-are-the-owners).

> **Today the server refuses, records and alerts. It does not remember.** A caller who breaks a rule is refused each
> time, but nothing counts the refusals, and nothing in the server shuts a caller or a token off. That is Phase 4.
> Until it exists, shutting a caller off is [done by hand at the identity provider](#shutting-a-caller-off-today).

## The rules in short

1. No verified token, no service. *Built.*
2. Whatever is not explicitly allowed is refused, and the refusal says which rule refused it. *Built.*
3. The record is written before the decision takes effect. What cannot be recorded is not done. *Built.*
4. A caller who keeps breaking rules is slowed at 3 strikes, shut off for 30 minutes at 6, and shut off until a person
   decides at 10. *Planned, Phase 4.*
5. A shut-off holds from the next request, on every server instance, even though the token is still valid.
   *Planned, Phase 4.*
6. Automatic shut-offs of 30 minutes end by themselves. Permanent revocation takes a person's word, or proof that
   cannot be a mistake. *Planned, Phase 4.*
7. If the server cannot tell whether a caller is shut off, it refuses. *Planned, Phase 4.*
8. Nobody is punished for what an upstream service returned, or for a fault of the server's own. *Planned, Phase 4.*

## Complete audit

### What must be on the trail

| # | Rule | Status |
|---|---|---|
| A1 | Every message the server receives leaves one record: who, what, let through or not, and by which rule | Built |
| A2 | A record is on disk before the tool runs, and before a refusal is answered | Built |
| A3 | Refusals before sign-in are recorded: a refused token, a foreign origin, the per-address limit | Built |
| A4 | Records are chained, so an edited, removed or moved line is found; `--verify-audit` checks a file | Built |
| A5 | No token and no declared secret is ever in a record | Built |
| A6 | When the trail cannot be written, changes are refused; everything else is refused too unless `Audit:ReadWhenUnavailable` is `allow` | Built |
| A7 | Every outbound call leaves a record with host, method and result | Planned: P2.6, P3.8 |
| A8 | How a tool call ended, and how long it took, is on the trail and not only in the ordinary log | Proposed: P3.8 |
| A9 | Requests with no token, and requests for a host the server does not answer for, are recorded once per address per minute | Proposed: P3.9 |
| A10 | Every strike, throttle, suspension, revocation and administrative action leaves a record | Planned: Phase 4 |
| A11 | Someone who can rewrite the whole audit file is still found out | Partly built: the collector's copy shows it. A keyed chain is proposed in P3.10 |

[The audit trail](08-AUDIT-TRAIL.md) describes the record, the files and how to check them.

### What is not on the trail today

An investigator needs to know what the trail cannot answer.

- **Outbound calls.** The `upstream` member of a record is always `null`.
- **Whether a tool succeeded.** The record says the call was admitted. The outcome and the duration are in the ordinary
  log, joined by `trace_id`.
- **Requests with no token, and requests with a wrong `Host` header.**
- **Health probes and the public metadata document.** Neither carries an identity or reveals anything.
- **A server that refuses to start.** The reason is on the process's error output.
- **Lost copies.** The collector's copy can miss records when the collector is down. The file has them all, and the gap
  shows in the running number.

## When a token stops working

### Today

All of these are built. "Refused" means the request is answered `401` and recorded as `authn_login_fail`, unless the
row says otherwise.

| What | When it stops |
|---|---|
| Any token | 30 seconds after its `exp`; that is the clock difference allowed |
| A token for a Write tool | 5 minutes after it was issued (`iat`). Refused with rule `token-age`; the same token still reads |
| A token for an Irreversible tool | 60 seconds after it was issued. Refused with rule `token-age` |
| A confirmation for an Irreversible tool | 120 seconds after it was asked for, or on first use |
| A token issued more than 30 seconds in the future | At once |
| A token whose issuer is not configured | At once, with no call to that issuer |
| A token with the wrong audience, signature or algorithm, or without `exp` | At once |
| A token without `sub`, `jti`, `iat` or the client claim its identity provider is configured with | At once |
| A token longer than 8,192 characters | At once, unread |

**The server sets no upper limit on a token's lifetime.** An identity provider that issues tokens for a day gives a
caller a day of reading after their account is closed. The maximum is decided, 15 minutes, and not built: it is rule S9
below. Until then, set the lifetime at the identity provider, to 15 minutes at most. The target is five.

### Once Phase 4 is built

Each request is checked against a shared list of shut-off callers and tokens, after the token is verified and before
anything else.

| # | Rule | Status |
|---|---|---|
| S1 | A caller is identity provider plus subject. The same subject at another identity provider is another caller and is not affected | Planned: P4.3 |
| S2 | A single token can be shut off without shutting off its caller | Planned: P4.3 |
| S3 | The list is read on every request, lists included. It is never cached: a cache is a delay under another name | Planned: P4.3 |
| S4 | The list is shared by every instance, so a shut-off holds everywhere from the next request | Planned: P4.3 |
| S5 | If the list cannot be read, every request is refused | Proposed: P4.3. The limits already work this way |
| S6 | A caller who is shut off is told so, and is not told why or by which rule | Proposed: P4.3 |
| S7 | An entry stays on the list at least as long as the caller's tokens can live | Planned: P4.3 |
| S8 | A token found on an outbound call is shut off at once. It has left the process, or was about to | Proposed: P4.3, with P2.6 |
| S9 | A token whose lifetime (`exp` minus `iat`) is over 15 minutes is refused, whatever the identity provider issued | Decided 2026-12-22, planned: P4.11. Without it S7 has no bound |

## What happens on unauthorised use

Every row is refused and recorded today, except where it says otherwise. The strikes are planned (Phase 4): **today
the column has no effect.** An error message names the rule in words the caller can act on, except where it would reveal
what the caller may not know.

### Before sign-in

The caller is unknown, so there is nobody to hold strikes. The per-address limit is what bounds these.

| What was done | The caller gets | On the trail | Strikes |
|---|---|---|---|
| Wrong `Host` header | `400` | Nothing (A9) | – |
| More than 60 requests a minute from one address | `429` | `excess_rate_limit_exceeded`, rule `address-rate`, WARN, once per address per minute | – |
| A foreign `Origin` | `403` | `malicious_cors`, rule `origin`, CRITICAL | – |
| No token | `401` with where to get one | Nothing (A9) | – |
| A token the server does not accept | `401` | `authn_login_fail`, rule `token`, WARN | – |

### After sign-in

| What was done | The caller gets | On the trail | Strikes |
|---|---|---|---|
| A tool, resource or prompt that does not exist, or that is not theirs to know of | "You may not use it, or it does not exist" | `authz_fail`, rule `not-permitted`, CRITICAL | 1, proposed |
| Something bound to another identity provider | The same words, so that nothing is confirmed | `authz_fail`, rule `idp-binding`, CRITICAL | 3 |
| A tool outside the token's scopes | The scope that is missing | `authz_fail`, rule `insufficient_scope`, CRITICAL | 3 |
| A Write or Irreversible tool with a token that is too old | How old it may be | `authz_fail`, rule `token-age`, CRITICAL | 0, proposed |
| A completion for something they may not use | A refusal | `authz_fail`, rule `unknown-item`, CRITICAL | 1, proposed |
| An argument the tool does not declare | The argument's name | `malicious_extraneous`, rule `extraneous-argument`, CRITICAL | 3 |
| An argument that does not fit the schema, is too long, or is not a number | What is wrong | `input_validation_fail`, rule `argument-schema`, `argument-length` or `not-a-number`, WARN | 1 |
| More calls than the caller's limit or the tool's limit | When to try again | `excess_rate_limit_exceeded`, rule `caller-rate` or `tool-rate`, WARN | 1, at most once a minute per limit (proposed) |
| An Irreversible tool from a client that cannot ask its user | That the client cannot confirm | `authz_fail`, rule `confirmation-unsupported`, CRITICAL | 0, proposed |
| A confirmation that expired, or was declined or left unanswered | Ask again | `authz_fail`, rule `confirmation`, CRITICAL | 0, proposed |
| A confirmation that was altered, or was given to another caller, for another tool or for other arguments | Ask again | `authz_fail`, rule `confirmation`, CRITICAL | 3, proposed |
| A confirmation used a second time | A refusal | `authz_fail`, rule `confirmation-replayed`, CRITICAL | 3, proposed |
| A kind of request the server does not serve, or one it cannot read | A protocol error | `request-kind`, `rejected-by-protocol` or `malformed-request` | 0, proposed: standard clients probe |
| An argument that steered an outbound call to a place the provider may not reach | *Not built (P2.6)* | `mcp_egress_denied`, CRITICAL | 5 |
| Any request while suspended | *Not built (P4.3)* | `authz_fail`, rule `suspended`, CRITICAL | 0, and the 30 minutes start again (proposed) |
| A revoked caller's token | *Not built (P4.3)* | `authn_token_reuse`, CRITICAL | 10, a hard signal |

The two `confirmation` rows share one rule name today. The code must tell them apart before they can weigh differently
(P4.10).

### Never the caller's fault

These cost no strikes, whoever was calling.

| What happened | What the server does | On the trail |
|---|---|---|
| The tool's answer is over its cap | Withholds the answer | `mcp_tool_denied`, rule `output-cap` |
| The limit store does not answer | Refuses | `sys_availability`, rule `limits-unavailable` |
| The audit trail cannot be written | Refuses | `sys_monitor_disabled`, rule `audit-unavailable`: on the ordinary log at once, on the trail when it writes again |
| Instructions aimed at the model in an upstream's answer | *Not built (P4.6).* One mark against the provider, none against the caller | `mcp_prompt_injection` |
| A provider's own code, or a redirect from an upstream, reaching for a forbidden host | *Not built (P2.6).* Stops the call; one mark against the provider | `mcp_egress_denied` |

## When a caller is shut off

*Planned, Phase 4.* Strikes are counted per caller over the last ten minutes, in the store every instance shares.

| Step | Reached at | What happens | How long | How it ends |
|---|---|---|---|---|
| 0. Refuse | Every breach | The request is refused and recorded | – | *Built today* |
| 1. Slow down | 3 strikes | The caller's limit and every tool limit are halved | 10 minutes | By itself |
| 2. Suspend | 6 strikes | Every request is refused, on every instance, from the next one | 30 minutes | By itself |
| 3. Hold for review | 10 strikes | As step 2, and a person is alerted | Until a person decides, at least 24 hours | An administrator reinstates or revokes |
| 4. Revoke | An administrator's word, or a hard signal | The caller's grant is revoked at the identity provider, and the hold stays | Permanent at the identity provider | An administrator, after the identity provider has let the caller back in |

**A hard signal** is something no honest caller can do by mistake. There is one: presenting a token after the caller was
revoked. It skips the steps.

**What each step must do:**

| # | Rule | Status |
|---|---|---|
| E1 | The step takes effect before the request that caused it is answered | Proposed: P4.2 |
| E2 | Each step leaves its own record: `mcp_caller_throttled`, `authn_login_lock`, `authn_token_revoked`. The record lists the refusals that led there | Proposed: P4.2. The first two names are new |
| E3 | Each step from 2 upward raises an alert | Proposed: P4.2 |
| E4 | Revocation is of the grant or refresh token. Revoking only an access token has been measured to change nothing | Planned: P4.4 |
| E5 | If the identity provider does not take the revocation, the hold stays, the server keeps trying, and `mcp_revocation_failed` is raised as CRITICAL | Planned: P4.4 |
| E6 | Requests refused before the limit check count against the caller's limit as well. Today they do not | Proposed: P4.9 |
| E7 | Every rule the server can refuse by has a weight. A rule without one stops the server at startup | Proposed: P4.10 |

### Who may shut off and let back in

*Planned, P4.7.*

- Only a caller with the scope `mcp:admin`, issued by the identity provider that `Authentication:AdminIdentityProvider`
  names. The same scope from any other identity provider is ignored.
- That identity provider is a Keycloak realm for administrators alone. No caller has an account in it, and no provider
  answers to it.
- An administrator can suspend a caller, shut off a token, reinstate a caller, order a revocation, and read a caller's
  strikes.
- Every one of these is recorded as `authz_admin` with who did it, to whom, and the reason they gave.
- An administrator cannot reinstate themselves. *Proposed.*

## Shutting a caller off today

Phase 4 is not built, so this is done by hand.

1. **Find the caller.** An alert, or the trail: `principal.idp`, `principal.sub`, `principal.client_id`.
2. **At the identity provider**, disable the account or the client, and revoke its grants and refresh tokens. No new
   token can then be issued.
3. **Wait out the tokens already issued.** They work for Irreversible tools for 60 seconds after they were issued, for
   Write tools for 5 minutes, and for Read tools until they expire. If that is too long, step 4 is the only faster way.
4. **To cut it short**, stop the server, or take the providers the caller can use out of `Providers:Enabled` and restart.
   Both hit every caller of those providers, not just one.
5. **Check it held.** After the last token expired, no new record names the caller in `principal`. Further tries appear as
   `authn_login_fail`, which names no caller: a refused token proves nothing about who sent it.

## What is not covered today

Each has a work item in the roadmap.

| Gap | What it means | Closed by |
|---|---|---|
| Refusals have no memory | A caller can be refused without end, and stays signed in | P4.1, P4.2 |
| No shut-off in the server | See the section above | P4.3 |
| No limit on token lifetime | Reading goes on for as long as the identity provider allowed | P4.11 |
| Refusals before the limit check are not counted against the caller | An authenticated caller can probe names, scopes and trust domains at the per-address rate, 60 a minute | P4.9 |
| No alert for a burst of refused tokens | Guessing tokens shows in the trail and alerts nobody | P3.11 |
| Outbound calls are neither guarded nor recorded | The declared hosts and methods are checked at startup and not on each call | P2.6–P2.10, P3.8 |
| The trail has not been checked on the shipped image | Its tests run without a container; the image could behave differently | P3.12 |
| Tool definitions are not pinned | A changed description reaches clients unnoticed | Phase 5 |

## Decisions that are the owner's

Until one is made, the recommendation is what this document states as the rule.

| # | Question | Recommendation, and why |
|---|---|---|
| D1 | Which identity provider is supported first | **Decided 2026-12-22: Keycloak.** Apache-2.0, run by the company itself, and already in the end-to-end tests |
| D8 | Does permanent revocation on strikes alone need a person | Yes. An agent can be steered into breaking rules by content its user never saw |
| D10 | Which identity provider the administrators come from | **Decided 2026-12-22: a Keycloak realm of their own.** Nobody who takes over an account or a client among the callers can let a caller back in with it |
| E-1 | What a request while suspended costs | No strikes, and the 30 minutes start again. The roadmap said 5, and 6 + 5 is over 10: a client that merely retried once would be held for review |
| E-2 | Does the hold at 10 strikes end by itself after 24 hours | No. A caller who reached it should not come back because nobody looked |
| E-3 | The weights marked "proposed" above | As stated. They separate a mistake (0 or 1) from an attempt (3 or more) |
| E-4 | A missing scope costs 3 strikes, even the first time | Keep it. A client that discovers scopes by trying is slowed for ten minutes on its first try, and suspended on its second. Lowering it to 1 is kinder to such clients and gives a prober more tries |
| E-5 | The maximum token lifetime (S9) | **Decided 2026-12-22: 15 minutes**, with 5 as the target. Higher is a longer shut-off by hand |
| E-6 | Should an administrator be able to shut off a whole client application, for all its users | Yes (P4.12). A compromised client is one `client_id` with many subjects, and shutting them off one by one is too slow |
