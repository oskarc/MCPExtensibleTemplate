# Open Work

What is started or decided and not finished, for the owner of this repository. What comes next is in the
[roadmap](../06-SECURITY-ROADMAP.md); the decisions about shutting callers off are in
[Access and enforcement](../09-ACCESS-AND-ENFORCEMENT.md#decisions-that-are-the-owners). Last gone through 2026-12-22.

## Fix first: two packages with known holes stop the build

CI restores packages with an audit, and two published vulnerabilities, both rated high, fail it. **Until they are fixed
nothing can be built or released without switching the audit off.**

| Vulnerability | Where it is | Fixed in | What to change |
|---|---|---|---|
| CVE-2026-128145 (GHSA-jhxf-6qff-p2jg): .NET denial of service, published 2026-12-10 | The .NET runtime in the shipped image, and `Microsoft.Bcl.Cryptography` 10.0.2 | 10.0.16 | The SDK in `global.json`, both image digests in the `Dockerfile`, the package, the lock files |
| CVE-2026-142212 (GHSA-r5w3-c3gf-w53h): YamlDotNet stack exhaustion, published 2026-12-02 | `YamlDotNet` 18.1.0, in the test project only | 18.1.2 | The version in `McpServerTemplate.Tests.csproj`, the lock files |

The first reaches what ships: a denial of service in the runtime is open to whoever can send the server a request.

To build locally before the fix, switch the audit off for that command only, and say so when reporting the result:
`dotnet build McpServerTemplate.sln -warnaserror -p:NuGetAudit=false`.

## Evidence that is owed

CI last ran on 2026-10-09 (run 37979974537, commit 338cda9). The fast suite passed, 896 of 896. The end-to-end suite
passed 135 of 136; the one failure is the first row.

| What | Why it is not done | What it takes |
|---|---|---|
| The sabotage record, retaken in full | It is taken by hand, and Docker on the development machine has been down since 1 October. A retake that day reached 38 of 113: 37 failed as they should and one was spoiled when Docker stopped. 14 newer tests were never taken. The partial record is uncommitted in the working tree, and the script continues from it | Docker running, nothing else using the end-to-end suite, then `bash scripts/e2e-sabotage.sh --all` with Git Bash, started by its full path |
| The audit trail on the shipped image (P3.12) | No end-to-end test reads the trail | Tests, each with its sabotage: Production behind TLS with Redis; the file's owner and mode; the last records on SIGTERM; one call with a real token leaving one record; a trail that cannot be written refusing a write |
| Independent verification of contracts 005 and 006, and of the incoming half of Phase 2 (003) | Never run | A reader who did not build them |
| Attack rounds against the audit trail | Never run | The same |

## Known limits of what is built

**The audit trail**

- The chain shows that a line was changed, removed, added or moved, unless every line after it was redone. It does not
  show that the end of the file is the end of what was written. The collector's copy does.
- A request the SDK turns away before the server's checks run is recorded just after it was refused, not before.
- More than 10,000 unanswered requests on one connection can leave a second record for a refused request. Never fewer
  than one.
- A refused argument's description quotes the schema library, which can name the value. Anything shaped like a credential
  is removed there too.
- Each record is flushed to disk: 1.8 ms measured once (300 in 531 ms, one machine). That caps one server at a few hundred
  requests a second. It is not a load test, and surviving a power cut has not been tested.
- The audit file gets the process's default mode, so any user inside the container can read it. The records hold argument
  values.

**The rest**

- One provider can reach another provider's outbound client. The egress guard closes it (P2.6).
- Redis has no password in the documented deployment. It is reachable only from the two other services there;
  [the configuration guide](../04-CONFIGURATION.md) says what to do if that changes.
- A Redis password with a comma in it cannot be used.
- Over stdio or a stream, a client that cannot answer a confirmation gets a generic error for an Irreversible tool. Nothing
  runs. Over HTTP the refusal names the reason.
- The lines a server writes when it cannot start, or crashes, do not begin with `sys_startup` or `sys_crash`. The end-to-end
  suite reads them as they are.
- The end-to-end harness has gaps that a dishonest test author could use:
  [listed in the testing guide](../03-TESTING-STRATEGY.md#what-the-harness-does-not-hold).

## Choices in force that can still be changed

Made while building, without asking. Each holds until you say otherwise.

| Choice | In force | Changing it |
|---|---|---|
| When an allowed call is recorded | When it is admitted, before the tool runs | Recording at completion instead would let something irreversible happen with no record. The outcome as an addition is P3.8 |
| The trail is down and the request changes nothing | Refused (`Audit:ReadWhenUnavailable` is `deny`) | A setting |
| The collector is down | Nothing is refused. The copy is dropped, counted and reported | A few lines. Every write then depends on a remote system |
| How long audit files are kept | 400 days | A setting |
| The chain has no key | Whoever can rewrite the whole file can rewrite the chain | About a day, and a key to manage (P3.10) |
| Files | One per server instance, a new one at each start, in `logs/audit` | Several processes writing one chain; a change to the `Dockerfile` |
| Requests with no token, or for a wrong host name | Not recorded | Proposed in P3.9 |
| Sign-on, discovery and notifications | Recorded | Leaving them out halves the volume and puts an exception in the rule |
| The collector's copy | OTLP over HTTP, written by hand | The OpenTelemetry packages replace about 250 lines and add dependencies |
| "The trail stopped" | CRITICAL. The OWASP vocabulary says WARN | One line |
| The refusal alert | Five for one caller in ten minutes. Not measured | A number in a rule file |

Set by judgement, never measured: 16 KB of arguments per record, and a collector queue of 10,000 records, sent 100 at a
time, with one second to gather a batch and five seconds for an export.

**Two questions still open**

1. The fast suite's test step takes 36 seconds in CI. Contract 005 promised 31, before the audit trail's 97 tests. Accept
   36, or trim the slowest?
2. The end-to-end network has no route to the internet, and each run checks that. Is that what "no internet access, mock
   everything" meant?

## Notes for whoever builds next

**Recording from new code**

- A refused outbound call:
  `AuditScope.Current?.Event(AuditEvents.McpEgressDenied, description, new AuditDecision(AuditOutcome.Deny, rule))`, then
  `trail.Record(...)`, with `Upstream = new AuditUpstream(host, method)`. Budget and concurrency refusals use
  `AuditEvents.McpResourceExhaustion`. A refusal stands whether or not its record could be written.
- A tool definition that does not match its lock:
  `AuditEvent.System(AuditEvents.McpToolPoisoning, description, detail)`. The lock's hash goes in `AuditLifecycle`, where
  `tool_lock_sha256` is `null` today.

**Learned the hard way**

- The SDK refuses some requests before any incoming filter runs. "Every request passes the frame" is not true for them.
- The in-process HTTP server starts against a Redis that is not there, and serves everything in front of the limit check.
  Many tests that seem to need a container do not.
- An antivirus that inspects web traffic can rewrite plain HTTP even on 127.0.0.1. On one development machine an empty `401`,
  `403` or `429` arrives with its `Content-Length: 0` replaced by an unfinished `Transfer-Encoding: chunked`, and the client
  waits for ever. Three tests in `AuditHttpTests` time out there and pass in CI. The server is not at fault: fixed bytes sent
  from a plain socket are rewritten the same way. Try that before looking for a hang in the server.
- Restoring a file from a copy keeps the copy's older timestamp, so the next build reuses the broken binary. Touch the
  file.
- A component that the container builds and another class disposes is disposed twice.
- A scan of the source for rule names, tied to test names, finds the refusals no test reaches.
