Role: reviewer
Commit: 75b75b973f01a3bed350193c6d3b53c761aceedc
Verdict: pass

## Scope

Head `75b75b973f01a3bed350193c6d3b53c761aceedc`, base `origin/main` at `7feb9782e0d73017b1e35bcd5a554f9ef8502004`. Repair delta against `8645550783518dff67b43e6f690328d882b336fa`, together with the code it reaches: session, coverage, settling an interruption, schedule of the reconciliation, signals. The diff is the one `08-implementer.md` describes; the only commit after the one it names is a handover. The scope did not grow beyond the findings.

## Findings

No blocking finding.

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 7 | note | `src/Pengu/Features/Twitch/EventSub/EventSubService.cs`, `FindLossAsync` | The rule that a replaced connection may be dropped without a close message while the session continues has no test. Treating the `WebSocketException` as a loss leaves all tests of `EventSubServiceTests` green. The rule itself works (see *Checks run*), and without it the only consequence would be an avoidable interruption | Optional: a test in which the stub drops the previous connection instead of answering the close |

## Previous findings

- #1: closed. A run removes only the repetitions that were due when it started. Clearing all of them on any run is detected by three tests, clearing the later ones with the first due one by `EveryRequiredRepetitionTakesPlace`. The second input of the finding (a revocation) and the first one (a created subscription) each have a test with a run in between.
- #2: closed. The replaced connection is drained, and its result is checked before the session continues. A failed and a cancelled insert both end the session; its last message is not later than the lost event, also when the new connection receives messages meanwhile. Ignoring the loss, ignoring only the cancellation, and counting messages of the new connection too early are each detected.
- #3: closed. Both defects of the finding are detected now (`CreatedSubscriptionRequiresRepetition`, `RevocationRequiresRepetition`).
- #4: open, a note. Not part of this round; `00-lead.md` lists it as an undecided follow-up candidate.
- #5: closed. Removing the request is detected by `ReconnectMessageKeepsEvents`.
- #6: closed. The pools are cleared with the application, and `PostgresFixture` equals `origin/main`. At most 6 connections were open during three complete runs (sampled every second, including the one of the sampling).

Deviation recorded in `00-lead.md` (the session starts anew on the connection that is already assigned, instead of connecting again): justified. The old `EventSubSession` ends, so its interruption is settled with its own last message. The new one starts with the current time as `AssignedAt`, so a stream is covered again only with evidence from after the loss. The reconciliation is requested and repeated because of the new session. This is what the plan wants to achieve with the new connection, without another gap in the reception.

## Checks run

In the repository, on the reviewed commit:

- `dotnet tool run reihitsu-format --check`: 0 of 151 files need formatting, exit code 0.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 118 passed, 0 failed. Docker is not available.

Integration tests, in a copy of the commit outside the repository. There, `PostgresFixture` pointed at a local PostgreSQL 16 with `max_connections=100`, and the analyzers were switched off; everything else was unchanged. The copy and the server are deleted:

- `dotnet test -c Release --no-build` with everything except `DatabaseMigrationTests`, `ContainerImageTests`, `PageWidthTests` and `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`: 230 passed, 0 failed, three times (58 to 59 seconds).
- The six new or changed test cases while all processor cores were busy: passed four times.
- Nine deliberate defects, one at a time. The eight named under *Previous findings* were detected; the ninth is finding 7.
- Two test cases of my own, not committed. A required repetition that fails twice temporarily is tried again and records the stream; an additional assertion of mine on the number of runs failed, because the clock of the tests stands still and a stream therefore stays recent. The other one was meant to drop the previous connection, but the stub had already answered the close, so it proves nothing about that.
- Instead, a small program with a raw TCP server: after `CloseOutputAsync`, a dropped connection (closed or reset) gives a `WebSocketException`, a silent server gives a cancellation. This matches what `FindLossAsync` assumes.

Not run: the ten tests excluded above and the committed `PostgresFixture` with PostgreSQL 18; both need Docker, so CI is the first place that runs them. Nothing was checked against the real Twitch API, by decision of the maintainer.

Reviewed without a finding: the criteria that `07-reviewer.md` limited, 3 and 9, hold now; the repair does not touch the others, and their tests pass. `docs/architecture.md` describes both changes, and concept 6.2 agrees with them. No test was weakened. No new log entry contains a secret or the reconnect address.

The prompt contained no intended solution, suspected cause or hoped-for verdict. The maintainer's chat messages copied into the context were not used.

## Follow-up candidates

_None._ Finding 4 is already listed in `00-lead.md`.
