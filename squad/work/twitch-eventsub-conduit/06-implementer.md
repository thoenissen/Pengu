Role: implementer
Commit: d971cee8d1077f726e88016cdfce63c3e1fe1627
Verdict: done

## Changes
| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Features/Twitch/Api/*` | Token provider, API client, response types, exceptions | 1, 4, 9, 10 |
| `src/Pengu/Features/Twitch/EventSub/*` | `EventSubConnection` (one WebSocket), `EventSubReader` (reads it independently of the assignment), `EventSubSession`, `EventSubService` (conduit, session, reconnecting, storing), message types | 1 to 6, 10 |
| `src/Pengu/Features/Twitch/TwitchEventService.cs` | One loop for events and reconciliation: retries, giving up, schedule | 5, 6, 9 |
| `src/Pengu/Features/Twitch/TwitchStreamRecorder.cs`, `TwitchCoverage.cs` | Start, change, end, restart, missed end, last certain time | 7, 8, 9 |
| `src/Pengu/Features/Twitch/TwitchReconciler.cs` | Session, subscriptions, live state | 4, 9 |
| `src/Pengu/Features/Twitch/TwitchSettingsService.cs`, `TwitchCredentialsCheckService.cs`, `Components/Pages/Settings.razor(.cs)`, `Home.razor(.cs)` | Check on every save, undecryptable secret, state on the overview | 10 |
| `src/Pengu/Infrastructure/Database/*` | Entities in the context, migration `AddTwitchNotifications`, `DatabaseFailures` (moved out of `DatabaseMigrationService`) | 5, 7 |
| `tests/Pengu.Tests/Features/Twitch/*`, `Infrastructure/Database/DatabaseFailureInterceptor.cs`, `Hosting/PenguApplicationFactory.cs` | `TwitchServerStub`, `TwitchApplication` (application under test connected to the stub), tests | 11 |
| `docs/concept.md`, `architecture.md`, `operations.md`, `twitch.md` (new), `README.md` | As listed in the plan | |

Notes of `05-plan-reviewer.md`:

| # | Result |
|---|---|
| 12 (required) | Taken. A decryption that fails because of an `NpgsqlException` is thrown on, every other `CryptographicException` counts as "not set". Test `UnreadableKeysAreNoMissingSecret` |
| 13 (required) | Taken. Settling an interruption leaves a record alone when an unprocessed start of another stream was received until the last message. Test `ReceivedStartRevealsLostEnd` |
| 14 | Taken. Tests `RecentStartIsNotEnded`, `RecentEndIsNotReopened`, `RecentRestartIsLeftToEvents` wait for the repeated run without a trigger |
| 15 | Taken for the first half: title and game stay when a `channel.update` was received within the answer delay, and the run is repeated. Test `RecentChangeIsKept`. Not taken: an older change that is still waiting can overwrite the title of the reconciliation when the newer event was lost. It needs a lost event and a blocked queue at once, and the next run corrects it |
| 16 | Taken. Test `UnlistedConduitIsNotCreatedAgain` |
| 17 (required) | Taken. Test `EventThatCannotBeStoredEndsSession` |
| 18 (required) | Taken. Temporary are only: no answer or timeout, 408, 429, 5xx, transient database failures. Tests `RefusedSubscriptionDoesNotStopOthers`, `TemporaryFailureIsRepeated`, `RejectedCredentialsAreNotRepeated` |
| 19 | Taken. (a) `DatabaseFailures`; (b) stub and application share one clock |

## Deviations from the plan
- **Order of work**: the tests were written after the production code, not first. To compensate, 22 deliberate defects were introduced one at a time in a copy of the repository, each covering one rule (see *Tests*).
- Additional helper types: `EventSubReader`, `TwitchFailures`, `DatabaseFailures`, `TwitchReconciliationResult`, `EventSubTypes`, `EventSubConduit`.
- After a revocation message the reconciliation is also repeated after five minutes. The plan only requests one run; an answer that still lists the subscription as enabled would have delayed the repair by up to an hour.
- A stored end is also applied before a start when the record has already ended with an unknown end, not only when it is live.
- Every received message gets a time at least one microsecond after the previous one, so the order of the events is unambiguous without another column.
- `PostgresFixture` shortens the life of idle connections. Every test database has its own pool, and with the new tests more than 100 connections stayed open, which is the limit of the container. Seen locally as "too many clients already"; afterwards at most 11 connections were open.

## Tests
- New: `EventSubServiceTests`, `TwitchEventTests`, `TwitchStreamRecorderTests`, `TwitchReconcilerTests`, `TwitchSecretsTests` (integration); `EventSubConnectionTests`, `TwitchApiClientTests` (without a database). All tests named in the plan exist, partly with a more specific name.
- Changed: `HomeTests` (`ShowsTwitchStatus`), `SettingsPageTests` (`ShowsResultOfCheck`), `TwitchSettingsServiceTests` (two new tests; `IncompleteCredentialsAreNotReturned` stores a properly encrypted value, its assertions are unchanged).
- Deliberate defects: 20 of 22 were detected at once. The other two led to a corrected assertion in `RefusedSubscriptionDoesNotStopOthers` and the new test `LateSignalKeepsNewerSession`; both are detected now.

## Checks run
- `dotnet tool run reihitsu-format --force -- src/Pengu tests/Pengu.Tests`: 0 of 151 files formatted. `--check`: exit code 0.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --filter "Category!=Integration"`: 118 passed, 0 failed.
- Integration tests, with a local workaround that is not committed: `PostgresFixture` was replaced by one that points at a local PostgreSQL 16 with `max_connections=100`. `dotnet test` with everything except `DatabaseMigrationTests`, `ContainerImageTests`, `PageWidthTests` and `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`: 225 passed, 0 failed, three times in a row (46 to 48 seconds). The code was the one of the commit above, except for the fixture.
- Not run: the 10 remaining integration tests, because they start containers themselves, and the committed `PostgresFixture` with PostgreSQL 18. CI is the first place that runs them.
- Not verified: the real Twitch API, by decision of the maintainer. Only the public documentation was read again for the format of the messages and answers.

## Repairs
_N/A._

## Follow-up candidates
_None._
