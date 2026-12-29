Role: reviewer
Commit: 8645550783518dff67b43e6f690328d882b336fa
Verdict: findings

## Scope

Head `8645550783518dff67b43e6f690328d882b336fa`, base `origin/main` at `7feb9782e0d73017b1e35bcd5a554f9ef8502004`. Full review. The diff is the one `06-implementer.md` describes; the only commits after the one it names are handovers.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 1 | blocking | `src/Pengu/Features/Twitch/TwitchEventService.cs:369-380` (`ReconcileAsync`) | A pending repeated run is lost when another run happens before it is due. A completed run sets `_nextReconciliation` anew and clears `_isFollowUpRequired`, so an earlier run's request survives only if the new run finds its own reason. A created subscription and a revocation leave no such trace. Input 1: `stream.online` is missing and a stream has just started; saving the settings creates the subscription while `helix/streams` still answers "not live"; one minute later the settings are saved again. The repeated run no longer takes place, and the stream is recorded up to an hour later. Input 2: a revocation arrives while Twitch still lists the subscription as enabled, and any other run follows within five minutes: the subscription stays missing for up to an hour. This contradicts the plan (*Schedule*) and concept 6.2 ("the reconciliation is repeated after five minutes"). Reproduced for both inputs in a copy of the repository; the same tests without the second save pass | Keep the due time of a requested repetition until a run has started at or after it; a run in between may only bring the next run forward |
| 2 | blocking | `src/Pengu/Features/Twitch/EventSub/EventSubService.cs:229-237` (`RunConnectionAsync`), `EventSubReader.cs:125-137` (`DisposeAsync`) | After a reconnect message, an event that cannot be stored from the replaced connection is lost without a consequence. `TakeOver` continues the session, then `DisposeAsync` drains the old connection and suppresses the failure of `Completion`; nobody looks at it afterwards. Input: `stream.offline` arrives on the old connection, its insert is still running when the new session is assigned, and then fails (or takes longer than `CloseTimeout`, two seconds, and is cancelled). The event is not in the database, no new session follows, and `EventSubSession` counts as uninterrupted, so its last message still proves that the stream was live. The run after five minutes notices the end, but its time is lost. Criterion 3 says "without losing events"; the plan (*Storing fails*) and `docs/architecture.md` say that an event that cannot be stored ends the session. Reproduced in a copy with the existing interceptor: event missing, session not ended, no third connection | Check the result of the replaced reader after it was drained. When it failed for another reason than the closed connection, treat the session as interrupted. Add a test |
| 3 | blocking | `tests/Pengu.Tests/Features/Twitch/TwitchReconcilerTests.cs` | Two of the reasons for the repeated run have no effective test. Removing `FollowUpRequired` after a created subscription (`TwitchReconciler.cs:315`), or replacing `RequestReconciliation(true)` by `RequestReconciliation()` for a revocation (`EventSubService.cs:495`), leaves all 117 tests of the Twitch feature green. The first is a rule of the plan and of concept 6.2, the second a listed deviation. `RevocationRestoresSubscription` changes the status at the stub before the message, so the first run already repairs it | One test per reason, with a session older than the answer delay and an outdated first answer. The tests for finding 1 can cover both |
| 4 | note | `TwitchStreamRecorder.StartAsync`, `ReadChannelAsync` | Title and game of a start that comes from an event are not protected against outdated answers, unlike the ones of the reconciliation. When a title is changed shortly before going live, its `channel.update` has no effect (no live stream yet), and `helix/channels` may still answer the old title. No repeated run is scheduled for a start that comes from an event, so the old title stays up to an hour. Follows from the approved plan, but it will be visible with #10. Concept 6.2 can be read as if every new stream led to a repeated run | Request a repeated run after a recorded start, or prefer a stored `channel.update` from the answer delay |
| 5 | note | `EventSubService.cs:447` | The plan says that a reconciliation is requested after a reconnect message all the same. Removing the request leaves all tests green | Assert the run in `ReconnectMessageKeepsEvents` |
| 6 | note | `tests/Pengu.Tests/Infrastructure/Database/PostgresFixture.cs` | One of eight local runs of the integration tests used up the 100 connections of the server after 15 seconds. The connections then stayed idle for about five minutes, although `ConnectionIdleLifetime` is one second; 3 of 225 tests failed, and the run took 10 minutes. The other seven runs, two of them on a new server, had at most 13 connections. The cause is not known and the case could not be reproduced | Watch the first CI runs. Clearing the pool of a database when its application is disposed would not depend on the timer |

## Previous findings

_N/A._

## Checks run

In the repository, on the reviewed commit:

- `dotnet tool run reihitsu-format --check`: 0 of 151 files need formatting, exit code 0.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 118 passed, 0 failed. Docker is not available.

Integration tests, in a copy of the commit outside the repository. There, `PostgresFixture` pointed at a local PostgreSQL 16 with `max_connections=100`; everything else was unchanged:

- `dotnet test -c Release --no-build` with everything except `DatabaseMigrationTests`, `ContainerImageTests`, `PageWidthTests` and `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`: eight runs. The first: 222 passed, 3 failed (finding 6; the output was cut, only `TwitchReconcilerTests.RejectedCredentialsAreNotRepeated` is known by name; it failed while the test wrote to the database). The other seven: 225 passed, 0 failed, 47 to 60 seconds.
- Five test cases of my own, not committed: three fail as described in findings 1 and 2, the two controls pass.
- Deliberate defects against the tests of the Twitch feature: the two of finding 3 and the one of finding 5 were not detected. Processing in the wrong order and ending a record while an interruption is not settled were detected. Leaving out the same check for another live stream was not detected, but `StartAsync` settles the interruption itself, so this is no gap.

Not run: the ten tests excluded above and the committed `PostgresFixture` with PostgreSQL 18; both need Docker. Nothing was checked against the real Twitch API, by decision of the maintainer. I also could not confirm the filter `conduit_id` of `GET helix/eventsub/subscriptions`, because the API reference did not load completely; `03-plan-reviewer.md` lists it as checked against the documentation.

Reviewed without a finding: criteria 1, 2, 4 to 8, 10 and 11 hold and have an effective test; criterion 3 holds apart from finding 2, criterion 9 apart from the delay of finding 1. The required notes 12, 13, 17 and 18 of `05-plan-reviewer.md` are implemented and tested, the listed deviations are justified. No existing test was weakened. Secrets, token and reconnect address do not reach logs or pages. One migration matches the model; no new environment variable, gateway intent, page or endpoint.

The prompt contained no intended solution, suspected cause or hoped-for verdict. The maintainer's chat messages copied into the context were not used.

## Follow-up candidates

_None._
