Role: implementer
Commit: f7ab3a0e354342ebfe05a899d2b212a59af3bf6d
Verdict: done

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Infrastructure/Bot/ServerMessageSender.cs`, `ServerMessageStatus.cs`, `ServerMessageResult.cs` | `EditAsync`, status `Missing`, doc comments cover edits | All; `Missing`: deleted message |
| `src/Pengu/Features/Twitch/TwitchMessageUpdater.cs` (new) | Selects the messages that are out of date, edits them, stores the result, tells the time until the next refresh | All |
| `src/Pengu/Features/Twitch/TwitchEventService.cs` | Updating as the last step of the loop, wake-up for refresh and repetition, one log entry per series of failures | All |
| `src/Pengu/Features/Twitch/TwitchStream.cs`, migration `20261230195955_AddTwitchMessageContent` | Seven columns for what the message shows | Change, preview, end |
| `src/Pengu/Features/Twitch/TwitchAnnouncer.cs` | Stores the shown content together with `Sent` | Change, preview |
| `src/Pengu/Features/Twitch/TwitchStreamSetterExtensions.cs` (new) | The setters of the shown content, shared by announcer and updater | Change, preview |
| `src/Pengu/Features/Twitch/TwitchLastError.cs` (new) | `StoreErrorAsync`, moved out of the announcer | Rejected changes |
| `src/Pengu/Features/Twitch/TwitchMessageBuilder.cs`, `TwitchMessageContent.cs` | End line with the duration | End |
| `src/Pengu/Features/Twitch/TwitchAnnouncementState.cs` | `Deleted` | Deleted message |
| `src/Pengu/Features/Twitch/TwitchOptions.cs`, `TwitchNotification.cs`, `TwitchServiceCollectionExtensions.cs` | `PreviewInterval`, doc comment of `LastError`, registration | Preview |
| `docs/concept.md`, `docs/architecture.md`, `docs/twitch.md`, `docs/discord.md` | As planned; `docs/twitch.md` also has the sentence of note 8 | Documentation |

Notes of `05-plan-reviewer.md`: 8 is in *Test message and last error* of `docs/twitch.md`; 9 is `ChangeDuringPreparationIsUsed`; 10 is the log entry "The messages of the streams are not up to date yet: <reason>", covered by `TemporaryFailureIsLoggedOnce`.

## Deviations from the plan

- `UpdateAsync` returns `string?`, the first reason why an edit has to be repeated, instead of `bool`. `TwitchEventService` needs the reason for note 10; `null` corresponds to `false`.
- An exception for a single record is additionally logged by the updater with every attempt, like in `TwitchAnnouncer`. The sender logs an unknown outcome with every attempt, as planned.
- One more file, `TwitchStreamSetterExtensions.cs`, so that announcer and updater cannot store different sets of columns.
- An unknown outcome of an edit has its own error text, "Discord did not confirm the change of the message." It appears only in the log.
- Test names: the rate limit and the connection failure of an edit are in `PreventedEditIsNotAvailable` instead of `FailedEditIsClassified`; the end before a pause is `EndBeforePauseIsShown`; `MessageFromBeforeTheUpdateIsClosed` is `MessageFromBeforeTheUpdateIsEditedOnce`, because it also covers live streams.
- The start of an application with a bot moved from `TwitchAnnouncerTests` to `TwitchApplication.StartWithBotAsync`, because both classes need it.

## Tests

- New class `TwitchMessageUpdaterTests` with 26 cases (integration): the planned tests, `ChangeDuringPreparationIsUsed`, `EndBeforePauseIsShown` and `TemporaryFailureIsLoggedOnce`.
- `ServerMessageSenderTests`: `MessageIsEdited`, `FailedEditIsClassified`, `PreventedEditIsNotAvailable`, `EditInMissingChannelIsMissing`.
- `TwitchMessageBuilderTests.EndReplacesStart`.
- Support: edits in `DiscordRestClientStub`; `Edits`, `AssertEditsAsync`, `EndStreamAsync` and `ConfigureDiscord` in `TwitchApplication`.
- The tests were written before the production code, but not run without it, because they do not compile then. Instead, six single mutations of the finished code were run against `TwitchMessageUpdaterTests`, and each made at least one test fail: no check for a pause before the edit, no use of the last preview address, paused notifications counted as refreshable, state `Deleted` not stored, no wake-up for the refresh, failure logged with every attempt.

## Checks run

- `dotnet tool run reihitsu-format --force -- src tests`, then `--check`: "0 of 197 file(s) need formatting."
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --filter "Category!=Integration"`: 266 passed, 0 failed. Docker is not available, so the integration tests did not run in the repository itself.
- The integration tests ran in a temporary copy outside the repository, in which only `PostgresFixture` was changed to use a local PostgreSQL 16 (CI uses 18), with the analyzers off:
  - Without `DatabaseMigrationTests`, the `Deployment` tests and `PageWidthTests`, 512 tests ran twice. `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy` failed both times, because it starts its own container.
  - `PausedNotificationKeepsMessage` failed in one of these two runs. The cause was in the test: a refresh that is overdue after resuming can come before the closing, and the test did not allow that. After correcting the test, `TwitchMessageUpdaterTests` and `TwitchAnnouncerTests` passed four times in a row (70 tests each).
- Not run anywhere: the `Deployment` tests and `PageWidthTests`. `DatabaseMigrationTests.StartWaitsForDatabase` and `WrongPasswordStopsApplication` failed in the copy: the first needs Docker, and the local server accepts every password.

## Repairs

_N/A._

## Follow-up candidates

_None._ The outdated line 6 of `README.md` is already listed in `00-lead.md`.
