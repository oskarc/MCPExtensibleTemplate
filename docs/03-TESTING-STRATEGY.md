# Testing

What holds the server to its promises, how to run it, and what a new provider must be tested for.

## The suites

| Suite | What it runs | Time |
|---|---|---|
| `McpServerTemplate.Tests`, the fast suite | Single methods; the frame over an in-memory stream; the shipped HTTP server in-process, with real tokens; the built program as a child process | About half a minute |
| `McpServerTemplate.E2E`, the end-to-end suite | The shipped image in containers, called over the network | A few minutes |

Docker must be running: the fast suite starts Valkey, an open-source Redis, in a container, and fails
rather than skips without it.

```bash
dotnet test McpServerTemplate.Tests    # the fast suite
dotnet test McpServerTemplate.E2E      # the end-to-end suite
dotnet test McpServerTemplate.sln      # both

dotnet test McpServerTemplate.Tests --filter FullyQualifiedName~SmhiFormattersTests   # one class
dotnet test McpServerTemplate.Tests --collect:"XPlat Code Coverage"                   # with coverage
```

If the build stops on `NU1901`–`NU1904`, a package has a published vulnerability. The message names it: raise it to a fixed
version.

## What the fast suite holds

| Folder | What must stay true |
|---|---|
| `Frame/` | Every refusal the frame can make, one test each. Every way a policy or setting can disagree with what is served stops startup. A provider cannot remove, add or replace a check. Limits hold across two instances, and refuse when Redis is gone. A confirmation works once, for one caller, tool and set of arguments |
| `Audit/` | One record per refusal rule, written before it takes effect. A change is refused when its record cannot be written. Each kind of tampering is found. Secrets stay out. The shipped alert rules name only events the server writes |
| `Identity/` | Every way a token can be wrong is refused. Each identity provider reaches only its own providers. The transport and origin guards hold |
| `Infrastructure/` | Configuration failures exit with a reason. Nothing a caller sends can break or forge a log line. Upstream time budgets hold |
| `Providers/` | Output, input checks, error paths, and round trips against a fake upstream |
| `ServerProcessTests.cs` | The real program: startup, refusals before sign-in, stdio, and that it installs exactly the frame the other tests exercise |
| `DocumentationTests.cs` | Settings, links and terms in the documents match the server. `ServerProcessTests.cs` does the same for tool names |
| `RepositoryInvariantsTests.cs` | Build settings, no secrets in settings, provider declarations, the `Dockerfile` |

`McpServerTemplate.Testing` holds what both suites use: an identity provider that mints tokens, and a certificate authority
made fresh for each run. `McpServerTemplate.E2EHost` and `McpServerTemplate.TestIssuer` are for the end-to-end suite only and
never reach the shipped image.

## Tests for a new provider

A provider is not finished until these exist.

**1. It starts with its policy.** Every tool has one, every scope can be issued, every host is declared. `FrameHarness`
composes the frame the way the shipped server does:

```csharp
public class YourProviderPolicyTests
{
    [Fact]
    public void The_provider_starts_with_its_policy()
    {
        IReadOnlyList<IProviderModule> modules = [new YourProviderModule()];
        var settings = FrameHarness.Settings(modules);
        settings["Providers:YourProvider:BaseUrl"] = "https://api.example.com";

        using var server = FrameHarness.Compose(modules, settings, FrameHarness.Identity("your:read"));

        Assert.Contains("your_tool", server.GetRequiredService<PolicyRegistry>().Tools.Keys);
    }
}
```

**2. Its input checks refuse.** Each limit, just outside it. *Example*: `Providers/Smhi/SmhiCoordinateValidationTests.cs`

**3. Its output is right**, with full data and with none. *Example*: `Providers/Smhi/SmhiFormattersTests.cs`

**4. A failing upstream gives a useful error.** Not found, a server error, a timeout, a malformed answer. *Example*:
`Providers/JsonPlaceholder/JsonPlaceholderErrorPathTests.cs`

**5. A tool that writes or cannot be undone declares it.** Assert the risk class of every tool that is not `Read`. A write
declared as `Read` skips the token-age check, and nothing else will notice.

Never call the real API from a test: give the client an `HttpMessageHandler` that answers.

## Rules for a security test

- **See it fail first.** Break the thing it guards, watch the test go red for that reason, then restore it. When restoring
  from a copy, touch the file: an older timestamp makes the build reuse the broken binary.
- **Assert the rule, not only the refusal.** A request refused for the wrong reason is a test that proves nothing.
- **Assert that nothing happened.** The tool did not run, or the upstream was not called.
- **Assert the record.** A new refusal rule needs a test that reads the audit record it left.

## The End-to-End Suite

`McpServerTemplate.E2E` tests the thing that ships: the image built from the repository's `Dockerfile`, started in containers the way a deployment starts it, and called over the network.

**What a run starts**, each in its own container:
- the server's image, in Production, behind an nginx that terminates TLS with a certificate from a test authority made for that run
- Valkey, in Redis's place, for the limits
- Keycloak, a real identity provider, over HTTPS, and a small test issuer for the tokens a real identity provider will not mint, such as one with the wrong audience
- fakes for every upstream the providers call

**No internet.** The run's network has no route off it. Every outbound call a test makes is answered by a fake, and each run begins by proving the cut: a container on the run's network tries a public address and must fail, while the same attempt from an ordinary network succeeds. The test process reaches the containers through one door, published on `127.0.0.1` only.

**What it needs.** Docker, with the Docker CLI's `buildx` plugin, talking to the same engine the tests reach: the images are built by BuildKit (`docker buildx build`), as `docker build` builds them for an operator, and an image some other builder made is rebuilt, never run. One run at a time on a machine: the run's network uses a fixed address range.

**What it proves**, a class per promise: a standard MCP client signs in and lists tools; every refusal the earlier contracts promised, on the image; trust domains; limits across two servers; the documented deployment in [04-CONFIGURATION.md](04-CONFIGURATION.md), run as written; every startup refusal with exit code 78; what is in the image and what is not.

### Every test is shown to fail

A test that cannot fail proves nothing. Every end-to-end test declares a **sabotage**: one thing the harness weakens for that test alone — a setting left out, a container's environment, the network — when `MCP_E2E_SABOTAGE` names it. No code is edited. `McpServerTemplate.E2E/SABOTAGE-RECORD.md` holds, for each one, the test passing without the sabotage and failing with it, on the assertion that carries its claim.

```bash
bash scripts/e2e-sabotage.sh            # retake the entries whose test file has changed, or that are missing
bash scripts/e2e-sabotage.sh --all      # retake every entry afresh
bash scripts/e2e-sabotage.sh --dry-run  # list what would be retaken
```

On every push, a self-test checks that each end-to-end test has a sabotage, that each sabotage has an entry, and that each entry was taken on its test's file as that file is now. CI refuses to run with a sabotage switched on, so the reds themselves are retaken by hand, with `--all`. A test held back by decision is listed in `McpServerTemplate.E2E/HELD.md`, with the decision.

### What the harness does not hold

The harness checks itself — that the self-tests start no container, that each test reads only its own server's evidence, that every image is pinned by digest. Those checks are held against mistakes, not against a test author who sets out to get round them, and they have known gaps:

- Some read the source's spelling where others read compiled code: a class split across files that adds a fixture, a namespace-qualified spelling, or an image named in an unusual place can pass them.
- Two helpers still hand a test more than its own server's evidence if it asks for it.
- Project references are read as the Debug build has them, and one added inside a build target is not seen.
- Dockerfile inputs only BuildKit reads (a `# syntax=` or `# escape=` line, a `Dockerfile.dockerignore`) are not modelled by the fast checks. What reaches the image is still compared, file by file, by the end-to-end suite.
- Hard links, FIFOs and devices under `/app` are not compared; some of the test host's own refusals have no test of their own.
- A run killed outright leaves its containers behind until the next run sweeps them; an interrupted one (Ctrl+C) removes them itself.

The guard against a dishonest test is the sabotage record: a test whose claim can be broken without the test failing does not get an entry.

## CI

`.github/workflows/ci.yml` runs on every push, in two jobs. Each of these fails it:

- **The fast job**: a restore that differs from the lock files, or finds a package with a known vulnerability of any
  severity; any compiler warning; a failing fast test; a secret in the repository.
- **The end-to-end job**, within ten minutes: a sabotage left switched on, a failing test, or a container, network, volume
  or key directory left behind. Container logs are uploaded when a test fails.
