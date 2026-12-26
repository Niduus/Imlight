# Talk-step lookup regression check

Run from a checkout containing the QA baseline commit:

```powershell
pwsh -File tools/talk-step-lookup-check/run.ps1
```

The script extracts the exact baseline TalkStepCopies.cs into ignored obj/ and changes only
its namespace, compiling it beside the current TalkStepCopies.cs and real PersonaName.cs.
Typed synthetic quests, zones and object definitions substitute for the server's game resources.
The test compares every resulting persona name, the ordered semantic log messages, and the
summary changed/zone counts, intentionally ignoring the elapsed-time fields.

The paired benchmark makes six alternating-order measurements of 18,000 synthetic goals
in 250 zones, after warming the JIT and resetting lookup caches between variants. The fixture
resolves names and parses synthetic XML object definitions with a cache; no artificial sleeps
or client data are used. Counts are deterministic, but elapsed time can vary with the host,
JIT, allocation/GC and concurrent work. These timings are not measurements of real server
startup or predictions of the time saved on a specific server.
