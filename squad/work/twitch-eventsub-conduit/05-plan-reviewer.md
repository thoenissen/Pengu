Role: plan-reviewer
Commit: 4e4d0eca2f477b1c170a63585e6f1a61f7743ba7
Verdict: approve

## Findings

No blocking finding. The notes are small enough for the implementer to take along; none needs a new plan.

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 12 | note | Web interface, *A stored client secret that cannot be decrypted* | A failed read of the Data Protection keys looks the same as a value that cannot be decrypted. If the database fails between reading the settings and loading the keys, the credentials count as "not set", and `EventSubService` waits for the signal of the settings. It then stays *not configured* until somebody saves or restarts, although nothing is wrong. The window is small, but the outage does not heal | The keys are in the same database (`PersistKeysToDbContext`). Tried in a small program outside the repository: with a key repository that throws an `IOException`, `Unprotect` throws a `CryptographicException` whose `InnerException` is the `IOException`; the same value is decrypted once the repository answers again | Treat only a `CryptographicException` without a transient database failure inside as "not set" and let the other case fail as temporary. Or let the state *not configured* look again after a delay when a secret is stored |
| 13 | note | Last certain time | "Never a stream that nobody is told about" does not hold when a start event is still waiting while its session ends. Example: the end of the old stream is lost at 10:00 in a running session, a new one starts at 12:00 and its event is received, the Twitch API fails, the session is lost at 12:01. Processing the start now settles the interruption: `LastSeenLiveAt` becomes 12:01, and the new stream continues the old record. Without the loss, the plan creates a new record for the same facts | "Settling happens ... when a start event meets a live record", compared with "In a running session, a missing end means that an event was lost at an unknown time. Its last message is not used". A failing API and a lost session can have the same cause | Do not use the last message when the session itself still delivered the start of the next stream, and add this case to the list *missed restart*. Weaken the sentence: an end that Twitch loses within the last hour before an interruption cannot be recognized at all |
| 14 | note | Reconciliation, step 3; Schedule | "It is left to the events and the repeated run", but no repeated run is scheduled in this case. The condition is "a recorded live stream started less than five minutes before"; here the recorded stream is the old one, and the new one is not recorded. If its start event was lost, the next run is up to an hour away | Compare the last branch of step 3 with the third item of the schedule | Schedule the repeated run whenever a branch defers its decision. The planned test of "every branch of the five minutes" should assert that the run happens without a trigger from the test |
| 15 | note | Reconciliation, step 3; Processing | Title and game are the only values without protection against outdated answers. A run shortly after a `channel.update` can put the old title back, and it stays until the next run. The sentence that a waiting event cannot turn a record back also does not hold for changes: an older one that waited overwrites the title of the reconciliation, when the newer event was lost | The plan assumes that answers are up to five minutes old. "Live with the recorded ID: evidence; update title and game" has no such condition | Leave title and game alone when a change was applied less than the answer delay ago, or schedule the repeated run in that case |
| 16 | note | Connection, step 2 | The lookup of the conduit is not protected against outdated answers either. When the first assignment fails right after the conduit was created, `GET conduits` may not list it yet, and every attempt creates another one. The first five attempts take about half a minute. It heals once the stored ID is listed, but the unused conduits count towards the limit for 72 hours | The ID is kept in memory only "until it is stored". The failing first assignment is the case the plan itself cannot rule out, because the real API is not checked | Trust an ID that this process created for the length of the answer delay; if the conduit really does not exist, the assignment fails anyway |
| 17 | note | Tests | No named test covers an event that cannot be stored while it is received. The rule "a message that could not be stored does not count" protects the last certain time, and an implementation that logs the failure and reads on would pass every named test | `DatabaseFailureKeepsEvent` fails "while an event is processed"; `ConduitIsCreatedOnceWhenStoringFails` concerns the setting | Add a test with the existing interceptor: storing a `stream.offline` fails, a new session follows, and the reconciliation records the missed end |
| 18 | note | Processing, *Schedule* | "Temporary failure" is defined for events, but not for the reconciliation. If a permanently refused subscription (for example of a banned channel) or rejected credentials count as temporary, the whole run repeats every minute without an end, including `helix/streams`. That would come close to the polling that `AGENTS.md` forbids | "After a temporary failure in any of its steps, with the same increasing delays as events, until it has completed"; the longest delay of events is one minute | Define it: network, timeout, 429, 5xx and the transient failures of the database. Leave every other status to the hourly run and rejected credentials to the signal of the settings |
| 19 | note | Files; Tests | (a) The check for a transient database failure is a private method of `DatabaseMigrationService`, which is not in the list of changed files. (b) `ManualTimeProvider` only moves when a test advances it, while the waits use real time. Times that the stub creates (`created_at`, start of a stream, time of a message) have to come from the same clock, otherwise the coverage tests decide by accident | `FindTransientFailure` in `src/Pengu/Infrastructure/Database/DatabaseMigrationService.cs`; `tests/Pengu.Tests/Hosting/ManualTimeProvider.cs` | (a) Move the method to a shared type instead of copying it. (b) Give the stub the clock of the factory |

## Previous findings

- #1: closed. Only a session that has been assigned for the length of the answer delay is checked, by its ID; the signal names the session; the table states what runs without a session, conduit or credentials. Three tests.
- #2: closed. The described cases (sessions without an assignment, missing or revoked subscription, paused notification) no longer move the time; followed step by step through the rules and matched with the tests. What remains is the narrower case of finding 13.
- #3: closed. Transient failures of the database repeat without a limit, both loops survive everything except the shutdown, test `DatabaseFailureKeepsEvent`.
- #4: closed. Every trigger has a test that keeps the other triggers out of reach.
- #5: closed. One set of rules for both paths, and the order is stated.
- #6: closed. Limit of ten minutes and three attempts; the reconciliation no longer waits for a failing event.
- #7: closed. Same credentials keep the connection.
- #8: closed. `TwitchCredentialsCheckService`, and a defined result for a secret that cannot be decrypted; see finding 12 for one side effect.
- #9: closed for the reported case; see finding 16 for a related one.
- #10: closed. Sentence in concept 6.2.
- #11: closed. Sentence corrected.

## Maintainer questions

_None._

## Checked

- **Coverage**: compared the eleven criteria and the scope of #8 with the table, the approach and the test lists. Every criterion has a test that asserts it, and so has every trigger of the reconciliation. Dropping the check against the real API is covered by answer 1C.
- **Premise**: read the Twitch feature, `Home`, `Settings`, `Program.cs`, `PenguDbContext`, `DatabaseMigrationService`, the database registration, `PenguApplicationFactory`, `ManualTimeProvider`, `HomeTests`, `SettingsPageTests`, `TwitchSettingsServiceTests` and the beginning of `SecretsTests`. They are as described; the statement about `IncompleteCredentialsAreNotReturned` is correct, and changing its input does not weaken it. Nothing outside `squad/work` changed since `7feb978`. #5 and #7 are closed as completed. PostgreSQL 16 is installed at the named path.
- **Twitch API**: read the pages on conduits and WebSockets again (dev.twitch.tv, 2026-12-29): a session without use is closed after ten seconds (4003), only pongs may be sent, a notification for a disabled shard is dropped, a conduit without an active shard is deleted after 72 hours. The API reference could not be read completely this time; for the endpoints this review relies on the check in `03-plan-reviewer.md`. Nothing was called with credentials.
- **Last certain time**: followed the rules through a short and a long interruption, several lost sessions, a reconnect message, a changed conduit, a revoked subscription, a pause, a restart of the application, and an end lost in a running session. The results match the maintainer's answers, apart from finding 13.
- **Concept**: compared with 4.2, 6.1, 6.2, 6.4, 7 and 8. Every deviation is among the concept changes and covered by the maintainer's answers or follows from the existing text.
- **Conventions**: feature folder, logic in services, one migration, no new environment variable, gateway intent, bot permission, page or endpoint; conduit ID neither secret nor shown; texts in English; logs covered by `TwitchSecretsTests`. The repeated runs are bounded, so this is no polling, provided finding 18 is observed.
- **Tests**: checked for each named test whether it would fail without the change. Gap: finding 17.
- **Simplicity**: no new project or package. `TwitchCoverage` is the largest addition. Without it, only the evidence of the hourly run would remain, and a restart during a short interruption would usually create a new record, against the purpose of the maintainer's answer. No smaller design found that meets both.
- **Open questions**: none left; the plan describes the options chosen in `00-lead.md`. No new decision for the maintainer found. A secret that cannot be decrypted is shown with the existing texts, which can be mentioned in the pull request.
- **Not run**: no build and no tests of the repository, because the branch contains no code change.
- The prompt contained no intended solution, suspected cause or hoped-for verdict. The maintainer's chat messages that were copied into the context only repeat the answers in `00-lead.md` and were not used.

## Follow-up candidates

_None._
