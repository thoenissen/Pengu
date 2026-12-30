Role: planner
Commit: 5910312f640f40905fa6c91ad68e2cd55de63ce0
Verdict: plan ready

## #18

### Goal

After a streamer renames their Twitch channel, the Twitch page, the overview, the links to the channel and the messages of Pengu use the new login and display name by themselves, at the latest with the next hourly reconciliation. A channel that Twitch no longer returns keeps the names it has. A failure to read the names has no effect on anything else.

### Acceptance criteria

| Criterion | Met by | Test |
|---|---|---|
| After a rename at Twitch, the list, the overview and the link to the stream show the new name without any action of an administrator. | New step of `TwitchReconciler`, which runs with every reconciliation and stores changed names. `Notifications.razor`, `LiveChannels.razor` and the message builder already read `Login` and `DisplayName` from the notification. | `NotificationPagesTests.RenamedChannelIsShownWithNewName`, `TwitchMessageUpdaterTests.NewNameAppliesToMessage`, `TwitchApiClientTests.UsersAreFoundById` |
| A channel that Twitch no longer returns keeps its stored names and does not affect other notifications. | The step only changes notifications whose user ID is in the answer | `TwitchReconcilerTests.MissingChannelKeepsNames` |
| A failed refresh does not prevent the rest of the reconciliation. | The step runs through `RunStepAsync` and is the last one | `TwitchReconcilerTests.FailedNameRefreshDoesNotStopOtherSteps` |

### Approach

All production changes are in `src/Pengu/Features/Twitch`.

**`Api/TwitchApiClient.cs`** – new method next to `GetUserAsync`:

```csharp
public Task<IReadOnlyList<TwitchUser>> GetUsersAsync(TwitchCredentials credentials, IReadOnlyCollection<string> twitchUserIds, CancellationToken cancellationToken)
```

It delegates to the existing `GetForChannelsAsync<TwitchUser>` with the address `users?` and the parameter `id`, which splits into requests of at most 100 IDs. `TwitchUser` already has `Id`, `Login` and `DisplayName`.

**`TwitchReconciler.cs`** – new private method `RefreshNamesAsync(credentials, cancellationToken)`, called in `RunAsync` as the last step inside the existing `try`, after "Comparing the live state", through `RunStepAsync("Refreshing the names of the channels", ...)`:

1. Read all notifications without tracking, including paused ones. Return without a request when there is none.
2. Call `GetUsersAsync` with their `TwitchUserId`s.
3. For every returned user whose `Login` or `DisplayName` differs (ordinal comparison) from the notification with that `TwitchUserId`, set exactly these two columns with one `ExecuteUpdateAsync`, filtered by the ID of the notification.

Update the `<summary>` of the class, which lists what is compared.

Decisions:

| Decision | Reason |
|---|---|
| Part of the reconciliation, not an own timer or an event | The issue suggests it. It already runs on startup, hourly and after changes, and repeats temporary failures. The names are not a detected change of a stream, so this does not conflict with "do not poll". |
| Paused notifications are included | The Twitch page lists them too, and the criterion names the list without an exception. The other steps skip paused notifications, so they need their own query. |
| Last step | It is the least urgent one. A slow answer (`RequestTimeout` is 10 s) then does not delay restoring subscriptions or recording a missed start. Announcements still come after the whole reconciliation, so they use the new names. |
| `ExecuteUpdateAsync` on the two columns instead of saving tracked entities | The web interface can edit, pause or delete the notification at the same time. This overwrites nothing else, and a deleted notification is not a failure. `TwitchNotificationService` and `TwitchLastError` change notifications the same way. |
| No new value in `TwitchReconciliationResult` | `RunStepAsync` already sets `TemporaryFailure` when the failure can pass, which repeats the run. Every other failure waits for the next regular run. A rename is not a reason for the five-minute follow-up. |
| The message of a live stream is not edited because of a rename alone | It takes over the names with its next edit, at most ten minutes later through the refresh of the preview image. This is how a changed text already behaves (concept 6.4). `TwitchMessageUpdater` needs no change. |

### Discord surface

_None._

### Data and configuration

_None._ `Login` and `DisplayName` exist and have no unique index, so two channels that swap names cannot conflict. No migration.

### Concept and documentation

- `docs/concept.md` 6.2, new bullet after the one that begins "On startup, after every new session": the reconciliation also reads the login and the display name of every channel by its user ID, also for paused notifications, and stores changed names. After a rename at Twitch, the new name is therefore used after an hour at the latest, as long as Twitch answers. A channel that Twitch no longer returns keeps its stored names.
- `docs/concept.md` 6.4, bullet "A changed text or mention applies to the running message with its next edit and notifies nobody": add the changed name of the Twitch channel.
- `docs/concept.md` 6.1 and 8: no change. Section 8 already says that channels are identified by their user ID because the login can change.
- `docs/architecture.md`, bullet "Reconciliation": add the names to what `TwitchReconciler` checks, and that this is the last step and includes paused notifications.
- `docs/twitch.md`, section "Manage the notifications", bullet "Twitch channel": after "It cannot be changed afterwards; add another notification instead.", say that a rename at Twitch is taken over automatically within about an hour. In "Announcements", add the name to the bullet about a changed text or mention.

### Tests

Test support, `tests/Pengu.Tests/Features/Twitch/TwitchServerStub.cs`:

- `ListUsersAsync` also answers the query parameter `id`, and answers `400` when `login` and `id` together have no value or more than 100, like `ListChannelsAsync`.
- `AddUser` removes an earlier login of the same ID, so calling it again is a rename. Without this, the stub would return two users for one ID. `TwitchNotificationServiceTests.RenamedChannelCountsAsConfigured` calls it twice for one ID and only looks up the new login afterwards.

New tests:

| Project, class | Test | Asserts |
|---|---|---|
| `Pengu.Tests`, `TwitchApiClientTests` (no container) | `UsersAreFoundById` | For 201 users: all are returned with ID, login and display name, with 3 requests to `UsersRequest` |
| `Pengu.Tests`, `NotificationPagesTests` (integration) | `RenamedChannelIsShownWithNewName` | With a `TwitchApplication` and a short `ReconciliationInterval` (as in `PeriodicRunRepairsSubscription`), a connected channel and a live stream: after `AddUser` with the ID of the channel and a new name, and without a requested reconciliation, `/twitch` (`.notifications h2 a`) and `/` (`#live-channels a`) show the new display name and link to `https://www.twitch.tv/<new login>` |
| `Pengu.Tests`, `TwitchReconcilerTests` (integration) | `MissingChannelKeepsNames` | Three notifications: one unknown to the stub, one renamed, one renamed and paused. After `ReconcileAsync`, the first keeps `login1000`/`Name1000`, the other two have the new names |
| `Pengu.Tests`, `TwitchReconcilerTests` (integration) | `FailedNameRefreshDoesNotStopOtherSteps`, theory with `ServiceUnavailable` and `Forbidden` | While `UsersRequest` fails with the status, one run restores a deleted subscription and records a missed start (start more than five minutes ago), and the names stay. Asserts that `UsersRequest` was requested. After the failure is removed, the next `ReconcileAsync` stores the new names |
| `Pengu.Tests`, `TwitchMessageUpdaterTests` (integration) | `NewNameAppliesToMessage` | Like `ChangedNotificationAppliesToMessage`: after a rename and `ReconcileAsync` there is no edit; after the preview interval, the one edit contains the new display name and the new address, and there is still one message |

Existing test that has to change:

- `EventSubServiceTests.SessionIsAssignedAfterWelcome` compares the requests before the WebSocket connection with an exact list and filters `StreamsRequest` and `ChannelsRequest`, because a reconciliation can run at the same time. The new step adds `UsersRequest` to such a run, so it has to be filtered as well; otherwise the test becomes unreliable. This does not weaken the test: its subject is the order of token, conduit and connection.

Other existing tests: the stub returns no user for channels without `AddUser`, so their names stay. Where `AddUser` is used with a running reconciliation (`TwitchAnnouncerTests`, `NotificationPagesTests.ChangesReachTwitch`), the names equal the ones that were stored when the channel was added.

### Out of scope

- Messages of ended streams keep the name they were last edited with, because nothing edits them anymore.
- Applying the names that EventSub events carry. It would shorten the delay after a rename, but the hourly run meets every criterion.

### Open questions

_None._

### Notes

- #18 depends on #9, which is closed.
- `docker info` fails in this environment, so every new test except `UsersAreFoundById` runs only in CI.
- Nothing was built or executed for this plan; the statements come from reading the code.
- #17 is worked on in parallel on `claude/sweet-cannon-8vvc2s`. At the time of planning, that branch changes only files under `squad/work/`. Its issue also asks for changes to the concept, so conflicts in `docs/` are possible.

### Revision

_N/A._

### Follow-up candidates

_None._
