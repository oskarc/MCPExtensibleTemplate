# MCP Server Documentation

| Document | What it answers |
|---|---|
| [01 Architecture](01-ARCHITECTURE.md) | How is the server built, what does the frame check, and how do I add a provider? |
| [02 Architecture flowcharts](02-ARCHITECTURE-FLOWCHARTS.md) | The same, drawn |
| [03 Testing](03-TESTING-STRATEGY.md) | What is tested and how, and what must I test for my provider? |
| [04 Configuration](04-CONFIGURATION.md) | What does each setting do, and what does a whole deployment look like? |
| [05 Usage guide](05-USAGE-GUIDE-BEGINNERS.md) | What is this, and how do I get it running? No knowledge assumed |
| [06 Security roadmap](06-SECURITY-ROADMAP.md) | What must hold, what is built, and what is built next |
| [07 Security flowcharts](07-SECURITY-FLOWCHARTS.md) | The security design, drawn. Dashed is not built |
| [08 Audit trail](08-AUDIT-TRAIL.md) | What is recorded, where, and how do I check that nobody changed it? |
| [09 Access and enforcement](09-ACCESS-AND-ENFORCEMENT.md) | Who gets in, what happens on unauthorised use, and when is a caller or token shut off? |
| [Alert rules](siem/README.md) | What should wake somebody up? |
| [Open work](deferred/OPEN-WORK.md) | What is unfinished, and which choices can still be changed? |

`contracts/` holds the approved text of each finished piece of work, as history. Where a contract and a document disagree,
the document is right.

## Where to start

| You want to | Read |
|---|---|
| Try it | 05 |
| Build a provider | 01, then 03 for its tests |
| Deploy it | 04, then the alert rules |
| Judge how secure it is | 09, then 06: they say what is built and what is not |
| Investigate something that happened | 08 for the record, 09 for what each refusal means and [how to shut a caller off](09-ACCESS-AND-ENFORCEMENT.md#shutting-a-caller-off-today) |
| Continue the work | [Open work](deferred/OPEN-WORK.md), then 06 |

## Which document rules

Each fact is stated in one place, and the others link to it:

- a setting: 04
- a refusal, a strike, a shut-off: 09
- a record's fields and the files they are in: 08
- what is built and what is not: 06

Tests hold the documents to the server. A setting that does not exist, a tool name that is not served, or a link that leads
nowhere fails the fast suite. The roadmap is excused from the setting check, because it names settings that are not built.
