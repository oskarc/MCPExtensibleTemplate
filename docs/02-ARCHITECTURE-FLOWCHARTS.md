# Architecture Flowcharts

How the server is put together and how a request moves through it. Everything drawn here is built. The security design,
with what is planned, is in [07 Security flowcharts](07-SECURITY-FLOWCHARTS.md).

## 1. The system

```mermaid
graph TB
    Client["MCP client<br/>Claude, VS Code, your own"]
    IdP["Identity provider"]

    subgraph Server["The server"]
        T["Transport and identity<br/>HTTP with bearer tokens, or stdio in Development"]
        F["The frame<br/>audit step, request-kind gate, request gate"]
        M["MCP protocol<br/>what the enabled modules declare"]
        P["Providers<br/>each inside its own policy"]
    end

    Redis[("Redis<br/>limits, used confirmations")]
    Trail[("Audit trail<br/>chained file")]
    API["External APIs"]

    IdP -.->|"issues a token"| Client
    Client -->|"MCP"| T
    T -->|"who is calling"| F
    F -->|"admitted"| M
    M --> P
    P -->|"HTTPS"| API
    F <-->|"count"| Redis
    F -->|"every decision, first"| Trail
```

---

## 2. One tool call

```mermaid
sequenceDiagram
    participant C as MCP client
    participant T as Transport and identity
    participant A as Audit trail
    participant G as The frame
    participant R as Redis
    participant P as Provider
    participant U as External API

    C->>T: tools/call with a bearer token
    T->>T: Issuer, signature, audience, lifetime,<br/>algorithm, required claims
    T->>G: Request with its caller
    G->>G: A governed kind of request?<br/>Known tool, right identity provider,<br/>scope held, risk gate
    G->>R: Count for the caller and for the tool
    R-->>G: Within both limits
    G->>G: Arguments fit the tool's schema?
    alt Any check says no
        G->>A: Refused, and by which rule
        G-->>C: Error naming the rule
    else All say yes
        G->>A: Admitted
        G->>P: Run the tool
        P->>P: The tool's own input checks
        P->>U: HTTPS request, with retries and timeouts
        U-->>P: Answer
        P-->>G: Short text
        G->>G: Within the output cap?
        G-->>C: Result
    end
```

If Redis does not answer, the request is refused. If the audit trail cannot be written, a change is refused, and so is
everything else unless `Audit:ReadWhenUnavailable` is `allow`.

---

## 3. Startup

```mermaid
sequenceDiagram
    participant M as Program
    participant S as Settings
    participant F as The frame
    participant P as Provider modules

    M->>S: appsettings, environment, command line, read once
    M->>M: stdio outside Development? Refuse
    M->>F: Compose the server
    F->>F: Every governed setting known?<br/>Enabled providers exist?
    F->>P: Register your services, watched
    P-->>F: Only their own types and<br/>their HTTP client's plumbing
    F->>F: Register the frame last: limits, confirmations,<br/>audit trail, request gate
    M->>F: Check before serving
    F->>F: Installed checks are the frame's own<br/>Every item has a policy, every policy an item<br/>Scopes can be issued, hosts are exact<br/>Audit trail can be written
    alt Anything is wrong
        F-->>M: Exit 78, naming what to fix
    else All holds
        F-->>M: Log the installed frame and the policies
        M->>M: Serve
    end
```

---

## 4. The parts of a provider

```mermaid
graph LR
    List["BuiltInProviders.cs<br/>names the module"] --> Module
    Settings["appsettings.json<br/>Providers:Enabled<br/>Providers:YourApi"] --> DI

    subgraph Provider["Providers/YourApi"]
        Module["YourApiModule.cs<br/>name, policy, types, settings"]
        DI["YourApiServiceRegistration.cs"]
        Config["YourApiConfig.cs"]
        Client["YourApiClient.cs"]
        Tools["YourApiTools.cs, static"]
        Formatters["YourApiFormatters.cs"]
        Models["Models/"]
    end

    Module -->|"calls"| DI
    Module -->|"names"| Tools
    DI -->|"binds"| Config
    DI -->|"registers"| Client
    Tools --> Client
    Tools --> Formatters
    Client --> Models
    Formatters --> Models
```

---

## 5. Middleware and checks, in order

```mermaid
graph TB
    subgraph HTTP["Before MCP"]
        direction LR
        H1["Forwarded headers"] --> H2["HSTS, HTTPS"] --> H3["Host allowlist"] --> H4["CORS"] --> H5["Per-address limit"] --> H6["Health endpoints"] --> H7["Origin guard"] --> H8["Authentication"]
    end

    subgraph Frame["The frame, for every message"]
        direction LR
        F1["Audit step"] --> F2["Request-kind gate"] --> F3["Logging<br/>correlation id, time"] --> F4["Request gate"]
    end

    H8 --> F1
    F4 -->|"admitted, recorded first"| Tool["The tool runs"]
    F4 -->|"refused, recorded first"| No["Error naming the rule"]
    Tool --> Cap["Output cap"]
    Cap --> Answer["Answer"]
```

---

## 6. When something goes wrong

```mermaid
graph TB
    Call["Tool call"] --> Frame{"The frame's checks"}
    Frame -->|"refused"| E0["Error naming the rule<br/>The tool never ran"]
    Frame -->|"admitted"| Own{"The tool's own checks"}
    Own -->|"invalid"| E1["Error saying what is valid"]
    Own -->|"valid"| Up{"Call to the upstream"}
    Up -->|"timeout or 5xx"| Retry["Retry with a growing wait,<br/>within the policy's time"]
    Retry -->|"works"| Ok
    Retry -->|"still failing"| E2["Error: the upstream cannot be reached"]
    Up -->|"half of five or more calls failing"| E3["Circuit breaker open for 15 s:<br/>fails at once"]
    Up -->|"404"| E4["Error: not found"]
    Up -->|"200"| Ok["Format the answer"]
    Ok --> Cap{"Within the output cap?"}
    Cap -->|"yes"| Result["Result"]
    Cap -->|"no"| E5["Withheld, naming the cap"]
```

---

## 7. stdio or HTTP

```mermaid
graph TB
    subgraph Local["stdio: Development only"]
        LC["Client on the same machine"] -->|"stdin and stdout"| LS["Server, as the Development principal"]
        LS --- LM["Limits in memory"]
    end

    subgraph Hosted["HTTP"]
        HI["Identity provider"] -.->|"token"| HC["Clients"]
        HC -->|"HTTPS"| HP["Proxy, terminates TLS<br/>required outside Development"]
        HP --> HS["Server at /mcp<br/>one or many instances"]
        HS --> HR[("Redis<br/>required outside Development")]
    end
```

---

## 8. Adding a new provider

```mermaid
graph LR
    A["1. Create<br/>Providers/YourApi"] --> B["2. Write the module:<br/>a policy for every tool,<br/>resource and prompt"]
    B --> C["3. Client, tools,<br/>formatters, models"]
    C --> D["4. List the module in<br/>BuiltInProviders.cs"]
    D --> E["5. Add Providers:YourApi<br/>and name it in<br/>Providers:Enabled"]
    E --> F{"6. Start the server"}
    F -->|"all holds"| G["Served to callers<br/>who hold the scopes"]
    F -->|"anything undeclared"| H["Refuses to start,<br/>saying what to fix"]
    H --> B
```

The rules for what a provider may register are in [01 Architecture](01-ARCHITECTURE.md#adding-a-new-provider).
