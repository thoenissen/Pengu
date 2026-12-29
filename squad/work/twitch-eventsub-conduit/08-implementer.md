Role: implementer
Commit: 5833b5542053ec953a79424731edb2554e843038
Verdict: done

## Changes
| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Features/Twitch/TwitchEventService.cs` | The due times of required repetitions are kept in a set of their own (`_followUps`), apart from the regular interval and the retry after a failure. An entry is removed only by a run that starts at or after it | 9 |
| `src/Pengu/Features/Twitch/EventSub/EventSubService.cs` | `TakeOverAsync` drains the replaced connection, then looks at its result (`FindLossAsync`) before the session continues | 3 |
| `src/Pengu/Features/Twitch/EventSub/EventSubReader.cs` | Documentation comment of `Session` | 3 |
| `docs/architecture.md` | Both behaviors, in *Receiving* and *Reconciliation* | |
| `tests/Pengu.Tests/Hosting/PenguApplicationFactory.cs` | Clears the connection pools when the application is disposed | 11 |
| `tests/Pengu.Tests/Infrastructure/Database/PostgresFixture.cs` | Back to the state of `origin/main`; the shortened connection lifetime is not needed anymore | 11 |

## Deviations from the plan
- An event of a replaced connection that is lost ends the `EventSubSession` and starts a new one on the replacement connection, which is already assigned. The plan (*Storing fails*) drops the connection and connects again. The consequences for reconciliation and last certain time are the same, without another interruption.
- The deviation "`PostgresFixture` shortens the life of idle connections" of `06-implementer.md` no longer exists.

## Tests
New, each seen failing with the production code of 1237604 (the new tests in a copy of the repository):

| Test | Finding | Failure before the fix |
|---|---|---|
| `TwitchReconcilerTests.RevocationRequiresRepetition` | 1, 3 | Not reached in time: restored subscription |
| `TwitchReconcilerTests.CreatedSubscriptionRequiresRepetition` | 1, 3 | Not reached in time: recorded start |
| `TwitchReconcilerTests.EveryRequiredRepetitionTakesPlace` | 1 | Not reached in time: recorded start |
| `EventSubServiceTests.EventLostDuringReconnectInterruptsSession` (insert fails; insert exceeds the close timeout) | 2 | Not reached in time: interrupted session (both cases) |

Changed: `EventSubServiceTests.ReconnectMessageKeepsEvents` also asserts one run after the move (finding 5). It passed before, because the behavior existed.

Deliberate defects in the copy, one at a time, against these tests; all seven were detected: no repetition after a created subscription, no repetition after a revocation, no run after a reconnect message, any run clears all repetitions, the first due repetition clears the later ones, the new connection confirms messages while the old one is still drained, a cancelled insert does not count as a loss.

## Checks run
In the repository:
- `dotnet tool run reihitsu-format --force -- <changed folders>`: 0 files formatted; `--check`: exit code 0.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 118 passed, 0 failed. Docker is not available.

Integration tests with a local workaround that is not committed: a copy of the tree in which `PostgresFixture` points at a local PostgreSQL 16 with `max_connections=100`; everything else was unchanged. `dotnet test` with everything except `DatabaseMigrationTests`, `ContainerImageTests`, `PageWidthTests` and `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`: 230 passed, 0 failed, four times (59 to 63 seconds).

Not run: the ten tests excluded above and the committed `PostgresFixture` with PostgreSQL 18; both need Docker. Nothing was checked against the real Twitch API, by decision of the maintainer.

## Repairs
| # | Result |
|---|---|
| 1 | fixed. A run in between neither removes nor moves the due time of a required repetition. Several pending repetitions are kept separately, so a later one is not lost when an earlier one is due |
| 2 | fixed. When the replaced connection ended with anything but a regular close or a `WebSocketException` (a storing failure or a cancelled insert), the session ends and a new one is published. While the old connection is drained, messages of the new one do not move `LastMessageAt`; otherwise it could have been later than the lost event. A server that does not answer the close within `CloseTimeout` also counts as an interruption, because unread events cannot be excluded then |
| 3 | fixed. One test per reason, see *Tests*; both defects of the finding are detected now |
| 5 | fixed. The defect of the finding is detected now |
| 6 | fixed, with one open point. See below |

Finding 6, what was examined:
- The server log of the reported run still existed in `/tmp`: first "too many clients already" 19 seconds after the start of the server, new databases only in bursts at 22:41, 22:46 and 22:51. Five minutes is the default `ConnectionIdleLifetime` of Npgsql.
- Every connection string of the application derives from the one of the fixture. Each test database has two pools, because `DatabaseMigrationService` changes the string. The connections stay in these pools after the application is disposed.
- The reviewed commit without the two lifetime settings of the fixture gives the same picture: 98 connections, all idle, after about 20 seconds, then "too many clients already"; 4 of 225 failed, 10 minutes 23 seconds.
- Cause: the pools outlive the application, and only the idle lifetime closes their connections. The pools are now cleared when the application is disposed. With this and the default lifetime, at most 4 connections were open in the four runs above (sampled every second).
- Not established: why the one-second lifetime had no effect in the reported run. The fixture used for that run does not exist anymore, so it cannot be ruled out or confirmed that it lacked the settings. The repair does not depend on them.

## Follow-up candidates
_None._
