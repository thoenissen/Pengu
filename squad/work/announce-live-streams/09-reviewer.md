Role: reviewer
Commit: 6a069a79e7e149f89ed430682a61f475ee76a354
Verdict: findings

## Scope

Full review of #10: base `27dcb2ee9b0ec787abe21ca376f4896612883356` (`origin/main`), head `6a069a79e7e149f89ed430682a61f475ee76a354`. The checkout is this head, and the diff is what `08-implementer.md` describes.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 16 | blocking | `tests/Pengu.Tests/Features/Twitch/TwitchServerStub.cs`, `AnswerImage` and its two callers; affects `TwitchImageServiceTests.PlaceholderIsNotUsed` and `TwitchAnnouncerTests.MissingImagesDoNotPreventMessage` | The tests for a missing image do not prove the rule on which it depends. The stub redirects to `/previews/404_preview.jpg` and says that the placeholder exists, but this path is answered by the same `HasPreview` branch, so with `HasPreview = false` it redirects to itself. A client that follows redirects ends with a `302`, not with the `200` of the real placeholder. With `AllowAutoRedirect = true` in `TwitchServiceCollectionExtensions` both tests still pass, although in production every stream without a preview would then show the grey placeholder of Twitch (criterion 5, concept 6.3). | Let the stub answer the placeholder path with `200` regardless of `HasPreview`. Checked in a copy: both tests then pass with the current code and both fail with `AllowAutoRedirect = true`. |
| 17 | note | `src/Pengu/Features/Twitch/TwitchAnnouncer.cs`, `AnnounceAsync(CancellationToken)` and the claim | Channel, mention and text are read once at the beginning of a pass; the claim checks live, state, deadline and pause again, but not these. When two announcements are due and the images of the first one time out, a change of the second notification from `@everyone` to nobody that is saved meanwhile is ignored, and the message still mentions `@everyone`. The window is limited to the requests of one pass. | Read the notification again right before the message is built, or accept it knowingly. |
| 18 | note | `src/Pengu/Features/Twitch/TwitchAnnouncer.cs`, `catch` in the loop of `AnnounceAsync(CancellationToken)` | No test covers that an exception while announcing one stream leaves the others alone. With the `catch` made ineffective, all 41 tests of `TwitchAnnouncerTests` pass. Failed messages, which criterion 7 names, are results and not exceptions, and these are tested. | Add a case in which preparing the first announcement throws and the second one is still sent. |
| 19 | note | `docs/twitch.md`, *Announcements*, first exception | "Pengu tries again until the message is sent or the stream has ended" is not complete: a stream that was discovered is given up 15 minutes after its start, also while Discord is not reachable. Concept 6.4 says so. | Name the limit there, or refer to the second exception. |

## Previous findings

Findings of the plan reviews that were left to the implementation:

| # | State | Reason |
|---|---|---|
| 13 | closed | The claim uses the same query as the selection, including the deadline; `TwitchAnnouncerTests.ConditionsAreCheckedAgainBeforeSending` |
| 14 | closed | `docs/operations.md` names `static-cdn.jtvnw.net` and its purpose |
| 15 | accepted | Accepted knowingly by the lead in `00-lead.md` |

## Criteria

| Criterion | Result |
|---|---|
| 1 to 4, 6 to 8 | Hold in the code, and the tests named in the plan prove them |
| 5 | Holds in the code; the proof for a missing image is not effective (finding 16) |

The deviations listed in `08-implementer.md` are justified. No other deviation from the plan was found.

## Checks run

In the repository:

| Command | Result |
|---|---|
| `dotnet tool run reihitsu-format --check` | `0 of 192 file(s) need formatting.` |
| `dotnet build -c Release` | `0 Warning(s), 0 Error(s)` |
| `dotnet test -c Release --no-build --filter "Category!=Integration"` | `Failed: 0, Passed: 249` |

Docker is not available, so the integration tests did not run in their real setup. As a substitute they ran in a copy outside the repository, with `PostgresFixture` connected to a local PostgreSQL 16 with password check:

- Everything except the namespace `Deployment`, `PageWidthTests` and `DatabaseHealthCheckTests`: `Failed: 1, Passed: 465`. The failed one is `DatabaseMigrationTests.StartWaitsForDatabase`; the implementer reports that it failed in the same substitute setup before the change. `WrongPasswordStopsApplication` passes with the password check.
- `TwitchAnnouncerTests`, `TwitchEventTests` and `ServerMessageSenderTests` passed three more times in a row.
- Not run: `Deployment`, `PageWidthTests`, `DatabaseHealthCheckTests` (they need Docker). CI has to confirm these and PostgreSQL 18.

Changes made in the copy to check the tests:

| Change | Result |
|---|---|
| No follow-up after a start event | `OutdatedTitleAtStartIsCorrected` fails |
| Interrupted announcements not settled | `InterruptedAnnouncementIsNotRepeated` fails |
| No retry after a temporary failure of the request | `TemporaryFailureIsRepeated` fails |
| No retry after a failed check of the channel | `PendingAnnouncementIsSentAfterRestart`, `DiscoveredStreamIsOnlyAnnouncedWhenRecent` fail |
| Result of a test message not stored | `TestMessageIsSent`, `LastErrorIsShown`, `ClosedPageDoesNotCancelTestMessage` fail |
| Image client follows redirects | No test fails (finding 16) |
| Exceptions of one announcement not caught | No test fails (finding 18) |

Not verifiable here, as the plan says: that external images need no *Embed Links* permission. A test message on a real server confirms it.

## Follow-up candidates

_None._
