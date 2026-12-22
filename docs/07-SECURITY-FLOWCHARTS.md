# Security Flowcharts

How the parts of the server's security move, drawn. The rules themselves are in
[Access and enforcement](09-ACCESS-AND-ENFORCEMENT.md) and the plan is in the [roadmap](06-SECURITY-ROADMAP.md). For the
parts of the server and how a provider fits in, see [Architecture flowcharts](02-ARCHITECTURE-FLOWCHARTS.md).

## How to read these diagrams

**A solid box is built. A dashed box is not.** Under each heading a line says which parts are missing and which phase
brings them.

| Colour | Meaning |
|--------|---------|
| Green | The request goes on, or a guarantee holds |
| Red | The request stops here, with the event or rule that is recorded |
| Amber | A decision: it can go either way |
| Blue | Outside the server and trusted: identity providers, Redis, the collector |
| Grey | Not trusted: never acted on without a check |

Names such as `authz_fail` are the event names on the audit trail. "Rule" is the record's `decision.rule`, which is what
an investigator filters on.

**The system:** [1. Trust boundaries](#1-trust-boundaries) · [2. A call from end to end](#2-a-call-from-end-to-end) ·
[3. Every way a call can be refused](#3-every-way-a-call-can-be-refused)

**Identity:** [4. Routing a token to its identity provider](#4-routing-a-token-to-its-identity-provider) ·
[5. Binding providers to identity providers](#5-binding-providers-to-identity-providers)

**The call:** [6. Risk classes and their gates](#6-risk-classes-and-their-gates) ·
[7. Confirming an irreversible action](#7-confirming-an-irreversible-action) · [8. The egress guard](#8-the-egress-guard) ·
[9. The four rate-limit layers](#9-the-four-rate-limit-layers)

**Consequences:** [10. From strikes to shut-off](#10-from-strikes-to-shut-off) ·
[11. Injection is not malice](#11-injection-is-not-malice) · [12. How a shut-off lands](#12-how-a-shut-off-lands)

**Guarantees:** [13. Startup refuses a misconfigured server](#13-startup-refuses-a-misconfigured-server) ·
[14. What happens when a dependency is down](#14-what-happens-when-a-dependency-is-down) ·
[15. A decision becomes an audit record](#15-a-decision-becomes-an-audit-record)

---

## 1. Trust boundaries

*Not built: the egress guard and the content check (Phase 2 outgoing half, Phase 4), and revocation (Phase 4).*

Two things are not trusted, for different reasons. The client may be hostile. An upstream's answer is text the model
will read, and text can carry instructions.

```mermaid
flowchart TB
    subgraph Untrusted["Not trusted"]
        C["MCP client<br/>agent or IDE"]
        U["The upstream's answer<br/>the model will read it"]
    end

    subgraph Control["Outside the server, trusted"]
        IDPA["Identity provider A"]
        IDPB["Identity provider B"]
        RED["Redis<br/>limits, used confirmations"]
        SHUT["Redis<br/>strikes, shut-off list"]
        COL["Collector<br/>a copy of the trail"]
    end

    subgraph Server["The MCP server"]
        EDGE["HTTP layer<br/>who is calling"]
        GATE["The frame<br/>decide and record"]
        FILE["Audit trail<br/>chained file"]
        EGR["Egress guard<br/>what may go out"]
        OUT["Content check<br/>instructions in the answer"]
    end

    subgraph Ups["Upstream APIs"]
        UA["SMHI forecast"]
        UB["SMHI observations"]
        UC["Demo API"]
    end

    C -->|"token and call"| EDGE
    IDPA -.->|"signing keys"| EDGE
    IDPB -.->|"signing keys"| EDGE
    EDGE --> GATE
    GATE <--> RED
    GATE <--> SHUT
    GATE -->|"one record per decision"| FILE
    FILE -->|"copied in the background"| COL
    GATE -->|"revoke"| IDPA
    GATE --> EGR
    EGR --> UA
    EGR --> UB
    EGR --> UC
    UA --> U
    U --> OUT
    OUT --> GATE

    classDef untrusted fill:#eceff1,stroke:#607d8b,color:#000
    classDef control fill:#bbdefb,stroke:#1565c0,color:#000
    classDef server fill:#c8e6c9,stroke:#2e7d32,color:#000
    classDef planned stroke-dasharray: 5 5
    class C,U untrusted
    class IDPA,IDPB,RED,SHUT,COL control
    class EDGE,GATE,FILE,EGR,OUT server
    class SHUT,EGR,OUT planned
```

No request reaches a tool without passing the frame. Until the egress guard exists, what a provider declares it will
call is a promise and not a limit.

→ [Roadmap §3.1](06-SECURITY-ROADMAP.md#31-request-pipeline)

---

## 2. A call from end to end

*Not built: the shut-off list, the egress guard and the content check.*

An allowed call to a tool. The record is on disk before the tool runs.

```mermaid
sequenceDiagram
    autonumber
    participant C as MCP client
    participant IDP as Identity provider
    participant H as HTTP layer
    participant G as The frame
    participant R as Redis
    participant A as Audit trail
    participant T as Tool
    participant API as Upstream API

    C->>IDP: ask for a token for this resource
    IDP-->>C: access token, audience is the resource URI
    C->>H: tools/call with the token
    H->>H: host, per-address limit, origin
    H->>H: route by issuer, then verify signature, audience, expiry, algorithm
    H->>G: request with a verified caller
    Note over G: Planned: read the shut-off list here
    G->>G: exists, trust domain, scope, token age
    G->>R: count against the caller and the tool
    R-->>G: within the limits
    G->>G: arguments against the schema
    G->>A: write the record, chained to the one before
    A-->>G: on disk
    G->>T: run with the checked arguments only
    T->>API: request through the provider's client
    Note over T,API: Planned: the egress guard sits here
    API-->>T: answer
    T-->>G: text
    G->>G: output cap
    Note over G: Planned: check the text for instructions
    G-->>C: result
```

If the record cannot be written, the call stops there and the tool does not run.

→ [Roadmap §3.1](06-SECURITY-ROADMAP.md#31-request-pipeline), [§3.5](06-SECURITY-ROADMAP.md#35-audit-event)

---

## 3. Every way a call can be refused

*Not built: the shut-off list and the egress guard.*

Top to bottom, in the order the server checks. Each red box is a refusal. Except where it says "not recorded", each
leaves one record, and the rule says why.

```mermaid
flowchart TB
    IN["A tools/call arrives"] --> H1{"Host in<br/>AllowedHosts?"}
    H1 -->|"no"| X1["400<br/>not recorded"]
    H1 -->|"yes"| H2{"Within 60 a minute<br/>from this address?"}
    H2 -->|"no"| X2["429<br/>rule address-rate"]
    H2 -->|"yes"| H3{"Origin absent<br/>or allowed?"}
    H3 -->|"no"| X3["403<br/>rule origin"]
    H3 -->|"yes"| H4{"A token?"}
    H4 -->|"no"| X4["401, where to get one<br/>not recorded"]
    H4 -->|"yes"| H5{"Issuer known, signature,<br/>audience, expiry valid?"}
    H5 -->|"no"| X5["401<br/>rule token"]
    H5 -->|"yes"| H6{"Caller or token<br/>shut off?"}
    H6 -->|"yes"| X6["refused<br/>rule suspended,<br/>or authn_token_reuse"]
    H6 -->|"no"| G0{"A kind of request<br/>the server serves?"}
    G0 -->|"no"| X7["rule request-kind"]
    G0 -->|"yes"| G1{"Does the tool exist?"}
    G1 -->|"no"| X8["rule not-permitted"]
    G1 -->|"yes"| G2{"Is it bound to the<br/>caller's identity provider?"}
    G2 -->|"no"| X9["rule idp-binding<br/>answered as if missing"]
    G2 -->|"yes"| G3{"Scope in the token?"}
    G3 -->|"no"| X10["rule insufficient_scope"]
    G3 -->|"yes"| G4{"Token fresh enough<br/>for the risk class?"}
    G4 -->|"no"| X11["rule token-age"]
    G4 -->|"yes"| G5{"Irreversible:<br/>confirmed?"}
    G5 -->|"no"| X12["rule confirmation or<br/>confirmation-unsupported"]
    G5 -->|"yes, or not needed"| G6{"Within the caller's and<br/>the tool's limits?"}
    G6 -->|"no"| X13["rule caller-rate<br/>or tool-rate"]
    G6 -->|"yes"| G7{"Do the arguments<br/>fit the schema?"}
    G7 -->|"no"| X14["rule extraneous-argument,<br/>argument-schema, argument-length<br/>or not-a-number"]
    G7 -->|"yes"| G8{"Irreversible:<br/>confirmation unused?"}
    G8 -->|"no"| X15["rule confirmation-replayed"]
    G8 -->|"yes, or not needed"| G9{"Is the record<br/>on disk?"}
    G9 -->|"no"| X16["rule audit-unavailable"]
    G9 -->|"yes"| RUN["The tool runs"]
    RUN --> E1{"Outbound call<br/>allowed?"}
    E1 -->|"no"| X17["mcp_egress_denied"]
    E1 -->|"yes"| O1{"Answer within<br/>its cap?"}
    O1 -->|"no"| X18["rule output-cap<br/>the answer is withheld"]
    O1 -->|"yes"| OK["The caller gets the answer"]

    classDef deny fill:#ffcdd2,stroke:#c62828,color:#000
    classDef gate fill:#ffe0b2,stroke:#ef6c00,color:#000
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000
    classDef planned stroke-dasharray: 5 5
    class X1,X2,X3,X4,X5,X6,X7,X8,X9,X10,X11,X12,X13,X14,X15,X16,X17,X18 deny
    class H1,H2,H3,H4,H5,H6,G0,G1,G2,G3,G4,G5,G6,G7,G8,G9,E1,O1 gate
    class OK,RUN pass
    class H6,X6,E1,X17 planned
```

If Redis does not answer at the limits, or when a confirmation is claimed, the call is refused with rule
`limits-unavailable`. Resources, prompts and completions pass the same gate, without the steps that belong to tools.

What the caller is told, and what each refusal will cost in strikes, is in
[What happens on unauthorised use](09-ACCESS-AND-ENFORCEMENT.md#what-happens-on-unauthorised-use).

---

## 4. Routing a token to its identity provider

*Built.*

The token's issuer is read without being trusted, only to choose which identity provider's checks to run. All real
validation comes after.

```mermaid
flowchart TB
    T["A bearer token arrives"] --> S1{"Longer than<br/>8,192 characters?"}
    S1 -->|"yes"| R1["401, unread"]
    S1 -->|"no"| S2["Read the issuer<br/>without trusting it"]
    S2 --> S3{"Is that issuer configured?"}
    S3 -->|"no"| R2["401<br/>no key is fetched"]
    S3 -->|"yes"| S4["Hand over to that<br/>issuer's own scheme"]
    S4 --> S5{"Signed with that<br/>issuer's keys?"}
    S5 -->|"no"| R3["401<br/>it named A and was signed by B"]
    S5 -->|"yes"| S6{"Issuer and audience exact,<br/>not expired, algorithm allowed?"}
    S6 -->|"no"| R4["401"]
    S6 -->|"yes"| S7{"sub, jti, iat and the<br/>client claim present, and iat not<br/>over 30 s in the future?"}
    S7 -->|"no"| R5["401"]
    S7 -->|"yes"| OUT["The caller<br/>identity provider, subject, client,<br/>token id, scopes, time of issue"]

    classDef deny fill:#ffcdd2,stroke:#c62828,color:#000
    classDef gate fill:#ffe0b2,stroke:#ef6c00,color:#000
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000
    class R1,R2,R3,R4,R5 deny
    class S1,S3,S5,S6,S7 gate
    class OUT pass
```

An unknown issuer is refused before any network call, so nobody can make the server fetch an address by inventing one.
No two identity providers may share an issuer. Each names the one claim that holds its client: `azp`, `cid`, `appid` or
`client_id`.

→ [Roadmap §3.8](06-SECURITY-ROADMAP.md#38-identity-providers-and-trust-domains)

---

## 5. Binding providers to identity providers

*Built, apart from the reviewed definitions (Phase 5).*

Each provider is bound to exactly one identity provider. Two providers may share one.

```mermaid
flowchart TB
    subgraph IdPs["Identity providers"]
        A["A<br/>staff"]
        B["B<br/>partners"]
    end

    subgraph Bind["Set in configuration, checked at startup"]
        PA["Smhi<br/>IdentityProvider = A"]
        PB["SmhiObs<br/>IdentityProvider = A"]
        PC["JsonPlaceholder<br/>IdentityProvider = B"]
    end

    subgraph Tools["Tools reachable that way"]
        TA["get_forecast<br/>get_current_weather"]
        TB["get_recent_temperature<br/>get_temperature_history"]
        TC["get_blog_post<br/>create_blog_post"]
    end

    A --> PA
    A --> PB
    B --> PC
    PA --> TA
    PB --> TB
    PC --> TC

    classDef idp fill:#bbdefb,stroke:#1565c0,color:#000
    classDef prov fill:#ffe0b2,stroke:#ef6c00,color:#000
    classDef tool fill:#c8e6c9,stroke:#2e7d32,color:#000
    class A,B idp
    class PA,PB,PC prov
    class TA,TB,TC tool
```

A caller from B neither sees the weather tools nor can use them. The list is filtered, and the use is checked again:

```mermaid
flowchart LR
    ALL["Every registered tool"] --> F1{"Bound to the caller's<br/>identity provider?"}
    F1 -->|"no"| H1["Not in the list"]
    F1 -->|"yes"| F2{"Scope in the token?"}
    F2 -->|"no"| H2["Not in the list"]
    F2 -->|"yes"| F3["Served as it was reviewed,<br/>from tools.lock.json"]
    F3 --> VIS["In the list"]
    H1 -.->|"called by name anyway:<br/>refused, diagram 3"| F1

    classDef hide fill:#eceff1,stroke:#607d8b,color:#000
    classDef gate fill:#ffe0b2,stroke:#ef6c00,color:#000
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000
    classDef planned stroke-dasharray: 5 5
    class H1,H2 hide
    class F1,F2 gate
    class VIS,F3 pass
    class F3 planned
```

Hiding a tool is a convenience. The check on use is the control, so guessing a name gains nothing.

→ [Roadmap §3.8](06-SECURITY-ROADMAP.md#38-identity-providers-and-trust-domains)

---

## 6. Risk classes and their gates

*Not built: the shut-off list and asking the identity provider (Phase 4).*

Each tool declares a risk class. The class decides how recent the caller's sign-in must be, and so how long a token
that should no longer work still does.

```mermaid
flowchart TB
    CALL["Trust domain and scope passed"] --> R{"Risk class"}

    R -->|"Read"| RUN1["Limits, arguments, record: runs<br/>an old token works until it expires"]

    R -->|"Write"| WR{"Issued within<br/>5 minutes?"}
    WR -->|"no"| DW["Refused<br/>rule token-age"]
    WR -->|"yes"| RUN2["Limits, arguments, record: runs<br/>an old token works for 5 minutes"]

    R -->|"Irreversible"| IR{"Issued within<br/>60 seconds?"}
    IR -->|"no"| DI["Refused<br/>rule token-age"]
    IR -->|"yes"| IC{"Confirmed?<br/>diagram 7"}
    IC -->|"no"| DC["Refused, or asked to confirm"]
    IC -->|"yes"| ASK["Ask the identity provider<br/>whether the token still holds"]
    ASK --> RUN3["Limits, arguments, record: runs<br/>an old token works for 60 seconds"]

    classDef deny fill:#ffcdd2,stroke:#c62828,color:#000
    classDef gate fill:#ffe0b2,stroke:#ef6c00,color:#000
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000
    classDef planned stroke-dasharray: 5 5
    class DW,DI,DC deny
    class R,WR,IR,IC,ASK gate
    class RUN1,RUN2,RUN3 pass
    class ASK planned
```

A signed token cannot be called back. Until the shut-off list exists, its age is the only thing that ends it, and the
server sets no upper limit on how long a token may live.

→ [When a token stops working](09-ACCESS-AND-ENFORCEMENT.md#when-a-token-stops-working)

---

## 7. Confirming an irreversible action

*Built. No shipped tool is Irreversible; a test-only tool proves it.*

The server cannot make a client show a person anything. It can refuse to act without a confirmation it can verify, tied
to the exact arguments.

```mermaid
sequenceDiagram
    autonumber
    participant C as MCP client
    participant G as The frame
    participant R as Redis
    participant A as Audit trail
    participant T as Tool

    C->>G: call an Irreversible tool with arguments
    G->>G: trust domain, scope, token age
    G->>G: sign a statement over the caller, the tool,<br/>a hash of the arguments and the time
    G->>A: mcp_confirmation_required
    G-->>C: confirm this, with the signed statement
    Note over C: The client shows the operation<br/>and collects an answer
    C->>G: the same call, the answer and the statement
    G->>G: verify the signature and compare

    alt matches, accepted, within 120 seconds
        G->>R: claim the statement's id
        alt first use
            G->>A: mcp_tool_confirmed
            G->>T: run
            T-->>C: result
        else already used
            G-->>C: refused, rule confirmation-replayed
        end
    else declined, too late, or for something else
        G-->>C: refused, rule confirmation
    end
```

The arguments are inside the signature, so a confirmation for a harmless call cannot be used for a harmful one. The
claim in Redis makes it work once. The server keeps nothing else between the two calls.

→ [Roadmap §3.4](06-SECURITY-ROADMAP.md#34-server-enforced-confirmation-for-irreversible-tools)

---

## 8. The egress guard

*Not built. This is the next work: Phase 2, outgoing half.*

The frame will own every provider's outbound client, with this guard attached.

```mermaid
flowchart TB
    REQ["A provider makes a call"] --> E1{"Is the host exactly one<br/>the provider declared?"}
    E1 -->|"no"| B1["Stopped<br/>mcp_egress_denied"]
    E1 -->|"yes"| E2{"https?"}
    E2 -->|"no"| B2["Stopped"]
    E2 -->|"yes"| E3{"A declared method?"}
    E3 -->|"no"| B3["Stopped"]
    E3 -->|"yes"| E4{"Does it carry<br/>the caller's token?"}
    E4 -->|"yes"| B4["Stopped<br/>and the token is shut off"]
    E4 -->|"no"| E5["Calls at once and<br/>calls a day: within budget"]
    E5 --> E6["Resolve the name once"]
    E6 --> E7{"A private, loopback<br/>or link-local address?"}
    E7 -->|"yes"| B5["Stopped"]
    E7 -->|"no"| E8["Connect to that address<br/>redirects are not followed"]
    E8 --> E9["Read, and stop<br/>one byte past the cap"]
    E9 --> REC["Recorded<br/>host, method, result"]

    classDef deny fill:#ffcdd2,stroke:#c62828,color:#000,stroke-dasharray: 5 5
    classDef gate fill:#ffe0b2,stroke:#ef6c00,color:#000,stroke-dasharray: 5 5
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000,stroke-dasharray: 5 5
    class B1,B2,B3,B4,B5 deny
    class E1,E2,E3,E4,E7 gate
    class REQ,E5,E6,E8,E9,REC pass
```

Connecting to the address that was checked closes the gap where a name points somewhere safe during the check and
somewhere private a moment later. Not following redirects stops an allowed host from sending the call elsewhere.

**Today** a provider's calls have time limits, retries and a circuit breaker. Hosts and methods are checked when the
server starts and not when a call is made, and most answers are read whole before their size is checked.

→ [Roadmap, Phase 2 outgoing half](06-SECURITY-ROADMAP.md#phase-2-outgoing-half-next)

---

## 9. The four rate-limit layers

*Not built: the provider's own limit (L4).*

```mermaid
flowchart TB
    REQ["Request"] --> L1["L1, by address<br/>60 a minute<br/>before sign-in"]
    L1 -->|"over"| O1["429<br/>rule address-rate"]
    L1 -->|"under"| AUTH["The caller is known"]
    AUTH --> L2["L2, by caller<br/>120 a minute unless set<br/>every tool together"]
    L2 -->|"over"| O2["rule caller-rate"]
    L2 -->|"under"| L3["L3, by caller and tool<br/>set by the tool's policy"]
    L3 -->|"over"| O3["rule tool-rate"]
    L3 -->|"under"| L4["L4, by provider<br/>calls at once, calls a day"]
    L4 -->|"over"| O4["mcp_resource_exhaustion"]
    L4 -->|"under"| RUN["The tool runs"]

    classDef deny fill:#ffcdd2,stroke:#c62828,color:#000
    classDef layer fill:#ffe0b2,stroke:#ef6c00,color:#000
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000
    classDef planned stroke-dasharray: 5 5
    class O1,O2,O3,O4 deny
    class L1,L2,L3,L4 layer
    class RUN,AUTH pass
    class L4,O4 planned
```

Each protects something else: L1 the token check, L2 the server from one caller, L3 a tool from an agent in a loop, L4
the upstream and the bill. L2 and L3 are counted in Redis, so they hold across instances.

→ [Roadmap §3.6](06-SECURITY-ROADMAP.md#36-rate-limit-layers)

---

## 10. From strikes to shut-off

*Not built. Phase 4.*

Strikes are counted per caller over the last ten minutes.

```mermaid
stateDiagram-v2
    [*] --> Normal
    Normal --> Slowed: 3 strikes
    Slowed --> Normal: 10 minutes pass
    Slowed --> Suspended: 6 strikes
    Suspended --> Normal: 30 minutes pass without a try
    Suspended --> Held: 10 strikes
    Held --> Normal: an administrator reinstates
    Held --> Revoked: an administrator revokes
    Revoked --> Normal: an administrator, once the<br/>identity provider has let them back in

    note right of Slowed
        The caller's limit and every
        tool limit are halved.
    end note

    note right of Suspended
        Every request is refused,
        on every instance.
    end note

    note right of Held
        As suspended, and a person
        is alerted. Does not end
        by itself.
    end note

    note right of Revoked
        The grant is revoked at the
        caller's identity provider.
    end note
```

A burst of heavy breaches can skip steps: the count decides, not the step before. A revoked caller who presents a token
again is a hard signal and is recorded as `authn_token_reuse`.

Suspensions end by themselves on purpose. A system that can lock out real users for good, on its own, sooner or later
does.

→ [When a caller is shut off](09-ACCESS-AND-ENFORCEMENT.md#when-a-caller-is-shut-off)

---

## 11. Injection is not malice

*Not built. Phase 4.*

An agent can be steered into a breach by text an upstream returned. Counting that against the user would let any
poisoned source shut off honest callers.

```mermaid
flowchart TB
    V["Something is wrong"] --> Q{"Where did it start?"}

    Q -->|"In the caller's request"| S["Strikes against the caller"]
    Q -->|"In an upstream's answer"| N["mcp_prompt_injection<br/>no strikes"]
    Q -->|"In the server or a provider's code"| P["No strikes"]

    S --> LAD["Slow, suspend, hold"]
    N --> NP["The text is cleaned<br/>before the model sees it"]
    N --> NH["A mark against the provider"]
    P --> NH

    LAD --> REC["Recorded, with a hash of the<br/>tool answer that came before"]
    NP --> REC
    NH --> REC
    REC --> INV["An investigator can tell<br/>the cases apart"]

    classDef bad fill:#ffcdd2,stroke:#c62828,color:#000,stroke-dasharray: 5 5
    classDef warn fill:#ffe0b2,stroke:#ef6c00,color:#000,stroke-dasharray: 5 5
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000,stroke-dasharray: 5 5
    class S,LAD bad
    class V,Q,N,NH,P warn
    class NP,REC,INV pass
```

It is recorded either way. What changes is who bears the consequence.

→ [Never the caller's fault](09-ACCESS-AND-ENFORCEMENT.md#never-the-callers-fault)

---

## 12. How a shut-off lands

*Not built. Phase 4. Until then it is [done by hand](09-ACCESS-AND-ENFORCEMENT.md#shutting-a-caller-off-today).*

Two mechanisms: the shared list works at once and covers this server; revocation at the identity provider takes longer
and covers everything.

```mermaid
sequenceDiagram
    autonumber
    participant S as Strike counter
    participant R as Shut-off list in Redis
    participant N1 as Instance 1
    participant N2 as Instance 2
    participant H as Administrator
    participant IDP as The caller's identity provider
    participant AG as The caller

    S->>R: shut off this caller
    Note over R,N2: Kept as long as a token can live.<br/>Never cached.
    AG->>N1: next request, with a token that is still valid
    N1->>R: shut off?
    R-->>N1: yes
    N1-->>AG: refused and recorded
    AG->>N2: tries another instance
    N2->>R: shut off?
    R-->>N2: yes
    N2-->>AG: refused and recorded

    Note over S,H: At 10 strikes a person is alerted
    H->>IDP: revoke the grant, or the refresh token
    alt the identity provider takes it
        IDP-->>H: authn_token_revoked
        AG->>IDP: asks for a new token
        IDP-->>AG: refused
    else it does not
        IDP-->>H: mcp_revocation_failed, CRITICAL
        Note over R: The shut-off stays, and<br/>the server keeps trying
    end
```

A cache in front of the list would be a delay in the shut-off. Revoking only the access token changes nothing: the
caller asks for a new one.

→ [When a token stops working](09-ACCESS-AND-ENFORCEMENT.md#when-a-token-stops-working)

---

## 13. Startup refuses a misconfigured server

*Not built: the tool lock (Phase 5).*

Any one of these stops the server with exit code 78 and one line on its error output:
`MCP Server cannot start: {reason}`. The order in the diagram is for reading.

```mermaid
flowchart TB
    S["The process starts"] --> V1{"stdio only in Development?<br/>every setting one the server reads?"}
    V1 -->|"no"| E["Exit 78<br/>the reason on the error output"]
    V1 -->|"yes"| V2{"Identity providers: https issuers,<br/>none shared, one known client claim?"}
    V2 -->|"no"| E
    V2 -->|"yes"| V3{"Each provider bound to<br/>exactly one identity provider?"}
    V3 -->|"no"| E
    V3 -->|"yes"| V4{"Every tool, resource and prompt<br/>has one policy, its scope<br/>in the catalog?"}
    V4 -->|"no"| E
    V4 -->|"yes"| V5{"Providers registered only<br/>what is theirs? The checks<br/>are the frame's own?"}
    V5 -->|"no"| E
    V5 -->|"yes"| V6{"Outside Development: a trusted<br/>proxy, allowed hosts, Redis?"}
    V6 -->|"no"| E
    V6 -->|"yes"| V7{"Tools as they<br/>were reviewed?"}
    V7 -->|"no"| E7["Exit 78<br/>mcp_tool_poisoning"]
    V7 -->|"yes"| GO["Serving<br/>first record: sys_startup"]

    classDef deny fill:#ffcdd2,stroke:#c62828,color:#000
    classDef gate fill:#ffe0b2,stroke:#ef6c00,color:#000
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000
    classDef planned stroke-dasharray: 5 5
    class E,E7 deny
    class V1,V2,V3,V4,V5,V6,V7 gate
    class GO pass
    class V7,E7 planned
```

A gap in the settings cannot become a gap in enforcement, because the server will not run with one. A server that
refuses to start leaves no audit record, so alert on the exit code. A crash exits with 70.

What else stops it:

- **Settings:** an unknown or retired key in a governed section; a request to reload settings while running, or a source
  that can; ASP.NET Core's own `AllowedHosts`, `ForwardedHeaders_Enabled`, `urls`, `http_ports` and `https_ports`, and
  any `Kestrel` key; a shutdown time for the HTTP server.
- **Addresses:** a resource whose path is not `/mcp`; an address that is not loopback in Development, or that the machine
  cannot bind; an allowed host that is not one exact name; a proxy entry that is not what its key says, or a network
  broader than a proxy needs; whitespace or an invisible character in a resource, authority or issuer.
- **Providers:** removing a registration, or registering anything but the provider's own types and its HTTP client; a
  namespace that holds another provider's; a declared tool the server does not serve; a tool whose annotations
  contradict its risk class, or whose input schema would not be enforced as it is written.
- **Files and stores:** a log file or audit directory the server cannot write; a `Limits:Redis` value the Redis client
  cannot read.

→ [Roadmap §3.2](06-SECURITY-ROADMAP.md#32-policy-model), [Configuration](04-CONFIGURATION.md)

---

## 14. What happens when a dependency is down

*Not built: the shut-off list and revocation (Phase 4).*

```mermaid
flowchart TB
    D{"What is down?"}

    D -->|"Redis"| R1["Everything that is counted<br/>is refused, reads included<br/>rule limits-unavailable"]
    R1 --> R2["Shut-off list unread:<br/>every request is refused"]

    D -->|"The audit file"| A1["Changes are refused<br/>rule audit-unavailable"]
    A1 --> A2["Everything else follows<br/>Audit:ReadWhenUnavailable<br/>default: refused"]

    D -->|"The collector"| C1["Served as usual<br/>the file has every record"]

    D -->|"An identity provider's keys"| J1["Keys already fetched are used"]
    J1 --> J2["Without them,<br/>its callers are refused"]

    D -->|"Revocation at the<br/>identity provider"| K1["The shut-off stays<br/>mcp_revocation_failed"]

    D -->|"An upstream API"| U1["The circuit breaker opens"]
    U1 --> U2["The caller is told to try later<br/>and gets no strike"]

    classDef gate fill:#ffe0b2,stroke:#ef6c00,color:#000
    classDef deny fill:#ffcdd2,stroke:#c62828,color:#000
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000
    classDef planned stroke-dasharray: 5 5
    class D gate
    class R1,R2,A1,A2,J2 deny
    class C1,J1,K1,U1,U2 pass
    class R2,K1 planned
```

What cannot be recorded is not done. The one dial is `Audit:ReadWhenUnavailable`, and it is set to refuse.

→ [Roadmap, invariant I7](06-SECURITY-ROADMAP.md#1-the-nine-invariants)

---

## 15. A decision becomes an audit record

*Built. Outbound calls and how a call ended are not on the trail yet (P2.6, P3.8).*

```mermaid
flowchart TB
    DEC["A decision, before it takes effect<br/>allow, deny or challenge"] --> B["Build the record"]

    B --> B1["Event name and level"]
    B --> B2["Caller: identity provider, subject,<br/>client, a hash of the token's id"]
    B --> B3["Provider, item, risk class,<br/>outcome and rule"]
    B --> B4["Trace and request id"]

    B1 --> RED["Redact"]
    B2 --> RED
    B3 --> RED
    B4 --> RED

    RED --> RD1["Arguments the policy<br/>calls sensitive"]
    RED --> RD2["Anything shaped<br/>like a secret"]
    RED --> RD3["Long values,<br/>kept as a hash"]

    RD1 --> CH["Add the hash of the line before"]
    RD2 --> CH
    RD3 --> CH

    CH --> F1["Written to the file and flushed"]
    F1 --> DO["The decision takes effect"]
    F1 --> F2["Copied to the collector<br/>in the background"]

    classDef build fill:#e1bee7,stroke:#6a1b9a,color:#000
    classDef pass fill:#c8e6c9,stroke:#2e7d32,color:#000
    class DEC,B,B1,B2,B3,B4,RED,RD1,RD2,RD3 build
    class CH,F1,F2,DO pass
```

The token never appears. An edited, removed or moved line breaks the chain, and `--verify-audit` names the first line
that does.

→ [The audit trail](08-AUDIT-TRAIL.md)
