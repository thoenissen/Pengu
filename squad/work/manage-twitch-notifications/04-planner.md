Role: planner
Commit: 524f4ec9a89feca43c64f1a45195fd24a039998d
Verdict: plan ready

## Goal

Administrators manage the announced Twitch channels on the Twitch page: they add a channel by its name or address, choose the Discord channel and the mention from lists of the bot, write the announcement text, and edit, pause, resume and delete notifications. A change reaches Twitch within seconds, because it triggers the existing reconciliation. The page says when the Twitch credentials are missing and which permission the bot lacks in a chosen channel. The overview lists the channels that are live.

Nothing is sent to Discord yet; that is #10.

## Acceptance criteria

| Criterion | Met by | Test |
|---|---|---|
| A channel is found by its name or address and shown with its display name | `TwitchChannelName`, `TwitchApiClient.GetUserAsync`, `TwitchNotificationService.AddAsync`, list on `/twitch` | `TwitchChannelNameTests`, `TwitchApiClientTests.UserIsFoundByLogin`, `NotificationPagesTests.ChannelIsAddedByNameOrAddress` |
| An unknown or already configured channel is rejected with a message | `TwitchNotificationErrors.UnknownChannel`, `AlreadyConfigured` | `NotificationPagesTests.UnusableChannelIsRejected`, `TwitchNotificationServiceTests.SimultaneousAddsStoreOneNotification` |
| Only text and announcement channels are offered | `ServerDirectoryProvider` filters by `ChannelType.Text` and `ChannelType.News`; the service accepts only offered IDs | `ServerDirectoryProviderTests.OnlyTextAndAnnouncementChannelsAreOffered`, `NotificationPagesTests.OnlyOfferedValuesAreAccepted` |
| A missing permission of the bot in the selected channel is shown | `TwitchPermissionCheck`; shown in the option of the channel select and at the notification in the list | `TwitchPermissionCheckTests`, `NotificationPagesTests.MissingPermissionIsShown` |
| Pausing and deleting remove the subscriptions at Twitch, resuming creates them | `SetPausedAsync` and `DeleteAsync` save and call `TwitchSignals.RequestReconciliation`; `TwitchReconciler` already does the rest | `NotificationPagesTests.ChangesReachTwitch` |
| The page shows when the Twitch credentials are missing and links to the settings | `TwitchSettingsService.GetCredentialsAsync` returns `null` | `NotificationPagesTests.MissingCredentialsAreShown` |
| An unknown placeholder is rejected with a message | `TwitchAnnouncementText.FindUnknownPlaceholders` | `TwitchAnnouncementTextTests`, `NotificationPagesTests.InvalidInputIsRejected` |
| Scope: a notification can be edited | `NotificationEditor` on `/twitch/{Id:int}`, `TwitchNotificationService.UpdateAsync` | `NotificationPagesTests.EditedValuesAreStored`, `.EditorKeepsStoredValues`, and `.InvalidInputIsRejected` and `.OnlyOfferedValuesAreAccepted` for the edit page |
| Scope: the overview lists the channels that are live | component `LiveChannels` on `Home` | `LiveChannelsTests`, `ApplicationTests.StartPageShowsBotStatus` |
| Concept 6.2 as extended by this plan: the reconciliation after a change is repeated | `RequestReconciliation(isRepeated: true)` in `AddAsync`, `SetPausedAsync` and `DeleteAsync` | `TwitchNotificationServiceTests.ChangesRequestRepeatedReconciliation` |

## Approach

### Decisions

| Decision | Reason |
|---|---|
| All pages stay static forms, like the settings page; no `InteractiveServer` | Every criterion can be met without it, and `AGENTS.md` allows it only where needed. It keeps the pages testable over HTTP |
| Subscriptions are created and deleted by the reconciliation, never by the page | `TwitchReconciler.CompareSubscriptionsAsync` already creates missing and deletes orphaned subscriptions, retries failures and keeps `TwitchCoverage` correct. Only the loop of `TwitchEventService` may use `TwitchCoverage`. `TwitchSignals.RequestReconciliation` is documented as the call to make after changing a notification |
| Every change of the active set calls `RequestReconciliation(isRepeated: true)` | After a quick pause and resume, or delete and add, the subscription still exists, so the reconciler requires no repetition itself. Events in between were dropped (`TwitchEventService.ProcessAsync` finds no notification), and Twitch can still answer with the earlier state. Editing channel, mention or text needs no reconciliation and requests none. The request always follows the successful save, because the loop could otherwise read the earlier state |
| Channels, roles and permissions come from the gateway cache of `DiscordSocketClient`, not from REST | The intent `Guilds` already delivers them, including the bot's own member. See the measurement under `Notes` |
| A missing permission is a warning; the notification is saved | The criterion says "shown", while the others say "rejected"; the credentials are likewise stored in any case |
| The Twitch channel of a notification cannot be changed; another one is a new notification | The recorded streams belong to the notification |
| One text field accepts both the name and the address | The issue describes one input |
| The page checks *View Channel* and *Send Messages* always, and *Mention Everyone* only for `@everyone` or a role that is not mentionable | Maintainer answer 1 |
| The default text is `{streamer} is now live on Twitch!`; a text is required and has at most 500 characters | Maintainer answer 2 |
| *Delete* asks for confirmation on the same page | Maintainer answer 3 |

### `Infrastructure/Bot`

- `ServerChannel`: `Id`, `Name`, `CategoryName` (nullable), `Permissions` (`ChannelPermissions` of the bot in this channel).
- `ServerRole`: `Id`, `Name`, `IsMentionable`.
- `ServerDirectory`: `Channels`, `Roles`.
- `ServerDirectoryProvider` (singleton, registered in `AddPenguBot`): `ServerDirectory? GetDirectory()`. It returns `null` when `GetGuild(ServerId)` or its `CurrentUser` is `null`: before the first connection there is no server, and between `READY` and `GUILD_CREATE` the server exists without channels and without the bot's member. During a later interruption the cached data stays usable.
  - Filter with `channel.GetChannelType() is ChannelType.Text or ChannelType.News`. Do not filter by class: threads, voice and stage channels are also `SocketTextChannel`.
  - Order the channels as Discord does: channels without a category first, then by the position of the category, the position of the channel and the ID.
  - Offer every role except the one for everybody, by descending position. Managed roles stay, because a booster role is one of them.

### `Features/Twitch/Api`

- `TwitchUser`: `Id`, `Login`, `DisplayName`.
- `TwitchApiClient.GetUserAsync(TwitchCredentials credentials, string login, CancellationToken cancellationToken)` returns `TwitchUser?` from `GET users?login=`. An empty list and status 400 (malformed login) both mean `null`.

### `Features/Twitch`

- `TwitchChannelName.TryParse(string? input, out string? login)` (static). It trims and accepts:
  - a name of 1 to 25 letters, digits and underscores, optionally with a leading `@`;
  - an address with or without `http(s)://`, on `twitch.tv`, `www.twitch.tv` or `m.twitch.tv`, whose path is exactly one such name; a trailing slash, query and fragment are ignored.

  Every other address is invalid. Taking the first segment of a longer path would add a wrong channel for `twitch.tv/videos/123` or `twitch.tv/popout/name/chat`. The login is lower-cased.
- `TwitchAnnouncementText` (static): constants for the four placeholders, `Default` (`{streamer} is now live on Twitch!`), `MaximumLength` (500), and `FindUnknownPlaceholders(string text)`. Every match of `\{[^{}]*\}` that is not exactly one of the four is unknown, so `{Title}`, `{ title }` and `{}` are rejected; a single brace is plain text. #10 replaces the same constants.
- `TwitchPermissionCheck.FindMissing(ServerChannel channel, TwitchMention mention, ServerRole? role)` (static) returns the name of the first missing permission in the order *View Channel*, *Send Messages*, *Mention Everyone*, or `null`. Only the first one, because Discord.Net clears *Mention Everyone* whenever *Send Messages* is missing, and everything when *View Channel* is missing; a list would name permissions that the bot has. *Mention Everyone* is checked for `Everyone` and for a role that is not mentionable.
- `TwitchNotificationInput`: `Channel`, `DiscordChannelId`, `Mention`, `Text`, all `string?`. `Mention` is `none`, `everyone` or the ID of a role, so one select covers it without a script.
- `TwitchNotificationErrors` (`[Flags]`, like `TwitchSettingsErrors`): `MissingChannel`, `InvalidChannel`, `UnknownChannel`, `AlreadyConfigured`, `MissingCredentials`, `RejectedCredentials`, `TwitchNotAvailable`, `ServerNotAvailable`, `InvalidDiscordChannel`, `InvalidMention`, `MissingText`, `TextTooLong`, `UnknownPlaceholder`.
- `TwitchLiveChannel`: `DisplayName`, `Login`, `Title`, `Game`.
- `TwitchNotificationService` (scoped, registered in `AddPenguTwitch`):
  - `GetAllAsync`, ordered by display name; `FindAsync(int id)`; both without tracking.
  - `AddAsync(TwitchNotificationInput)`: validates all fields so that every message appears at once, looks the channel up when its name can be parsed, compares the user ID (not the login) with the stored ones, saves, requests the reconciliation. A unique violation of `TwitchUserId` (`PostgresException.SqlState` is `UniqueViolation`) also becomes `AlreadyConfigured`, because a form can be sent twice. `TwitchCredentialsRejectedException` becomes `RejectedCredentials`, `TwitchApiException` becomes `TwitchNotAvailable` and is logged.
  - `UpdateAsync(int id, TwitchNotificationInput)`: validates Discord channel, mention and text with the same method as `AddAsync`, and saves nothing when one of them is invalid. It stores `DiscordChannelId`, `Mention`, `MentionRoleId` and `Text`; `MentionRoleId` becomes `null` when the mention is not a role. It ignores `Channel` and requests no reconciliation.
  - `SetPausedAsync(int id, bool isPaused)`, `DeleteAsync(int id)`.
  - `GetLiveChannelsAsync`: streams with `IsLive` joined with notifications that are not paused, ordered by display name. A paused notification keeps `IsLive` from before the pause, so the filter is required.
  - Update, pause and delete use `ExecuteUpdateAsync` and `ExecuteDeleteAsync`. A notification that somebody else deleted meanwhile is then no failure, and the update does not overwrite `LastError` or `IsPaused`. The database deletes the recorded streams by its cascade.
  - Posted IDs are accepted only when `ServerDirectory` offers them. This is the server-side check of the lists. Line breaks of the text are stored as `\n`, and the length is checked after this conversion, because a browser posts `\r\n`. A text of only white space counts as missing.

### Pages (`Features/Twitch`, each with a code-behind file)

- `Notifications.razor`, `/twitch`:
  - Message with a link to `/settings` when the credentials are missing; otherwise a link *Add channel* to `/twitch/add`. Existing notifications stay manageable without credentials.
  - Per notification: display name linked to `https://www.twitch.tv/<login>`, Discord channel, mention, text, *Paused* when paused, and the warnings: missing permission, Discord channel or role that no longer exists, lists not available. Actions: *Edit*, *Pause* or *Resume*, *Delete*.
  - *Delete* is the `summary` of a `details` element, which needs no script. It unfolds the sentence *Delete the notification for <display name>? Its recorded streams are deleted as well.* and the button *Delete permanently*. Only this button posts `DeleteId`.
  - One form around the whole list with the buttons `PauseId`, `ResumeId` and `DeleteId`, whose value is the ID (`[SupplyParameterFromForm(FormName = ...)] int?`). The form is rendered even when the list is empty; Blazor answers a post to a form that is not rendered with an error. After an action the page redirects to `/twitch`.
- `NotificationEditor.razor`, `/twitch/add` and `/twitch/{Id:int}`:
  - `EditForm` with `OnSubmit` and a `ValidationMessageStore`, as in `Settings.razor.cs`; fields Twitch channel (only when adding, otherwise the display name as text), Discord channel, mention, text (`InputTextArea`) with a line that names the placeholders. After saving it redirects to `/twitch`.
  - Defaults when adding: no Discord channel, *Nobody*, `TwitchAnnouncementText.Default`.
  - An option of the channel select reads `#name (category)`, followed by the missing permission if there is one. Independent of the mention only *View Channel* and *Send Messages* can be shown there; *Mention Everyone* appears in the list after saving.
  - A stored Discord channel or role that no longer exists selects an empty option *Select ...*, never the first real one.
  - **Render every option, including the empty one, *Nobody* and *@everyone*, from a loop over a list of value and label.** The static renderer marks an option as `selected` only when its value is dynamic. With a literal `<option value="everyone">`, editing an `@everyone` notification would show and then store the first option. This was measured, see `Notes`.
  - An unknown ID calls `NavigationManager.NotFound()`.
  - The form stays rendered when the lists or the credentials are missing; saving then shows the message.
- `LiveChannels.razor`, used by `Home.razor` below the states: heading *Live*, per channel the display name linked to Twitch, title and game; *No channel is live.* when empty. When `DatabaseFailures.FindTransient` recognizes the exception, it shows *The live channels are not available.* and logs a warning. The overview works without the database today and shows the states exactly when something is wrong; `ApplicationTests`, `SignInTests`, `SignOutTests` and `SecretsTests` open it without a database.
- `_Imports.razor` in `Features/Twitch` for the usings the pages share; the one in `Components` does not apply there.
- `wwwroot/app.css`: extend `.field input` to `select` and `textarea`; styles for the list, warnings and a less prominent button. Reuse the existing colors.

### Messages

| Error | Text |
|---|---|
| `MissingChannel` | Enter the name or the address of a Twitch channel. |
| `InvalidChannel` | Enter the name as it appears in the address of the channel, for example https://www.twitch.tv/name. |
| `UnknownChannel` | Twitch does not know this channel. |
| `AlreadyConfigured` | This channel is already configured. |
| `MissingCredentials` | The Twitch credentials are missing. |
| `RejectedCredentials` | Twitch rejected the credentials. Check them in the settings. |
| `TwitchNotAvailable` | The channel could not be looked up, because Twitch did not answer. Try again later. |
| `ServerNotAvailable` | The channels and roles are not available, because the bot is not connected to the server. |
| `InvalidDiscordChannel` | Select a Discord channel. |
| `InvalidMention` | Select who is mentioned. |
| `MissingText` | Enter the text of the announcement. |
| `TextTooLong` | The text can have at most 500 characters. |
| `UnknownPlaceholder` | Unknown placeholder: {name}. Available are {streamer}, {title}, {game} and {url}. |

## Discord surface

No new commands, events or gateway intents. The page checks bot permissions that Pengu did not check before: *View Channel*, *Send Messages* and, depending on the mention, *Mention Everyone*. The bot uses them for the first time in #10.

## Data and configuration

_None._ The table `TwitchNotifications` already has every column and the unique index on `TwitchUserId`. The length limit is checked in the service, so there is no migration. No new settings.

## Concept and documentation

- `docs/concept.md`
  - 6.1: the default text `{streamer} is now live on Twitch!`; a text is required, has at most 500 characters and is rejected when it contains an unknown placeholder; a channel is added by its name or address; the bot needs *View Channel* and *Send Messages* in the Discord channel, and *Mention Everyone* when the mention is `@everyone` or a role that is not mentionable; a missing permission is shown but does not prevent saving; deleting asks for confirmation and also deletes the recorded streams.
  - 6.2: the reconciliation also runs after a notification was added, paused, resumed or deleted, and is repeated after five minutes then.
- `docs/architecture.md`: folder table (`Features/Twitch`, "which cannot be managed yet"), `ServerDirectoryProvider` under *Bot*, the trigger under *Reconciliation*, and the static pages, the option loop and `LiveChannels` under *Web interface*.
- `docs/twitch.md`: a section *Manage the notifications* with adding a channel, the placeholders, pausing and deleting. It also explains the warning about a missing permission: the page names the first of *View Channel*, *Send Messages* and *Mention Everyone* that the bot lacks in the selected Discord channel (the last one only for `@everyone` or a role that is not mentionable); the notification is saved in any case; the permission is granted to the bot or its role in the permissions of the Discord channel or in the server settings. It says that the invitation in `docs/discord.md` does not grant these permissions, and that they are only needed once Pengu sends announcements.
- `README.md`: the note "Twitch notifications cannot be added yet" becomes: they can be managed, but nothing is announced yet.
- `docs/discord.md`: unchanged. The invitation and its permissions are in the scope of #10, and the bot uses none of them before, so "No bot permissions are required at the moment" stays true. The new section of `docs/twitch.md` explains why the page warns nevertheless.

## Tests

All in `tests/Pengu.Tests`. Integration tests need Docker, which is not available here, so they first run in CI.

Changes to the test infrastructure:

- `DiscordGatewayStub`: optional server (default none, so existing tests are unaffected). When set, `READY` lists it as unavailable and `GUILD_CREATE` follows with roles, channels with permission overwrites, a thread and the bot as its only member. Plus a way to send `CHANNEL_DELETE`.
- `TwitchServerStub`: `GET /helix/users` by `login`, and a method that adds a user with ID, login and display name.
- `TwitchApplication`: switch to run the bot; today it never does, and without the lists nothing can be saved.
- Every test that runs the bot waits until `ServerDirectoryProvider.GetDirectory()` returns the server before it opens a page, signs in or calls the service. The bot connects in the background, and `PenguApplicationFactory.CreateBrowserAsync` logs in and waits only without the bot.
- `PageWidthTests`: it requests the raw pattern of every page route, so `/twitch/{Id:int}` would fail with 404. Replace the parameter with the ID of a stored notification. Store one with the longest names (100 characters without spaces for channel and role) and run the bot, so that list and editor are measured with content.
- `EndpointAccessTests.GetPath`: use a number for an `:int` parameter; `value.txt` does not match the route, so the page would not be covered.

Unit tests (no Docker):

| Class | Asserts |
|---|---|
| `Features/Twitch/TwitchChannelNameTests` | Accepted: name, upper case, `@name`, addresses with and without scheme, `www`, `m`, trailing slash, query. Rejected: empty, spaces, other hosts such as `twitch.tv.example.com`, `twitch.tv/videos/123`, 26 characters |
| `Features/Twitch/TwitchAnnouncementTextTests` | The default text has no unknown placeholder; the four are known; `{foo}`, `{Title}`, `{ title }`, `{}` are found; a single brace is not; the default text is `{streamer} is now live on Twitch!` |
| `Features/Twitch/TwitchPermissionCheckTests` | One result per missing permission and mention, including a mentionable and a not mentionable role; only the first missing one |
| `Features/Twitch/TwitchApiClientTests` | `UserIsFoundByLogin`; an unknown login and status 400 return `null` |
| `Infrastructure/Bot/ServerDirectoryProviderTests` | Only text and announcement channels, no thread, voice, stage, forum or category; order; roles without everybody; permissions with an overwrite; `null` before the connection; a deleted channel disappears |
| `Hosting/ApplicationTests.StartPageShowsBotStatus` | Unchanged, plus the message of `LiveChannels` without a database |
| `Components/HomeTests` | Unchanged asserts; `LiveChannels` is replaced with `ComponentFactories.AddStub` |

Integration tests (`Category=Integration`):

| Class | Asserts |
|---|---|
| `Components/NotificationPagesTests.ChannelIsAddedByNameOrAddress` | After posting the form, the list shows the display name; user ID, login, channel, mention and text are stored |
| `.UnusableChannelIsRejected` | Messages for an unknown and an already configured channel (added once by name, once by address), rejected credentials and a failing Twitch; nothing is stored |
| `.EditedValuesAreStored` | Theory over the change of the mention: role to `@everyone`, `@everyone` to nobody, role to nobody, nobody to role, role to another role. The test posts the edit page with another Discord channel, the new mention and another text. Afterwards the database holds the new `DiscordChannelId`, `Mention` and `Text`, and `MentionRoleId` is the new role or `null`; the list shows the new channel, mention and text; the reopened editor has them selected |
| `.InvalidInputIsRejected` | On `/twitch/add` and on `/twitch/{id}` alike: messages for a missing Discord channel, a missing text, a text of only white space, an unknown placeholder and a text of 501 characters; the posted input is kept. After adding nothing is stored; after editing every column of the stored notification is unchanged, although the other posted fields are valid and differ. Only when adding: messages for a missing and an invalid Twitch channel. A text of exactly 500 characters with a line break is accepted on both pages |
| `.OnlyOfferedValuesAreAccepted` | On `/twitch/add` and on `/twitch/{id}` alike: a posted voice channel, foreign channel ID or unknown role is rejected with its message; nothing is stored or changed |
| `.MissingPermissionIsShown` | The option and the list name the permission; saving works |
| `.EditorKeepsStoredValues` | For each of none, role and `@everyone`: opening the editor and posting it unchanged stores the same values. The test reads the option with `selected`, like a browser |
| `.RemovedChannelOrRoleIsNotReplaced` | For a stored notification whose channel ID and role ID the bot does not offer, the list warns about both, and the editor selects the empty option of both selects |
| `.UnavailableListsAreShown` | Without a running bot, the list shows that the channels and roles are not available, and posting the editor shows the message of `ServerNotAvailable` and changes nothing |
| `.ChangesReachTwitch` | With `TwitchServerStub`: adding creates three subscriptions, pausing deletes them, resuming creates three, deleting deletes them. No reconciliation is requested by the test |
| `.DeletingAsksForConfirmation` | Every button `DeleteId` is inside a `details` element that is closed and whose text names the channel; posting it deletes the notification |
| `.MissingCredentialsAreShown` | Message with a link to `/settings` without credentials, and posting `/twitch/add` shows the message of `MissingCredentials` and stores nothing; no message with credentials |
| `.UnknownNotificationIsNotFound` | `/twitch/999` answers 404; posting `DeleteId` of a deleted notification leads back to the list |
| `Features/Twitch/TwitchNotificationServiceTests.SimultaneousAddsStoreOneNotification` | Of two simultaneous calls one stores the notification, the other returns `AlreadyConfigured` |
| `.RenamedChannelCountsAsConfigured` | A channel with another login and the same user ID is rejected with `AlreadyConfigured` |
| `.ChangesRequestRepeatedReconciliation` | For each of adding, pausing, resuming and deleting: after the call `TwitchSignals.TryTakeReconciliationRequest(out var isRepeated)` returns `true` and `isRepeated` is `true`. After a successful `UpdateAsync` and after a rejected `AddAsync` it returns `false`. See the setup below |
| `.UpdatingKeepsOtherValues` | `UpdateAsync` with new values and another `Channel` keeps `TwitchUserId`, `Login`, `DisplayName`, `IsPaused` and `LastError` |
| `.DeletingRemovesRecordedStreams` | The streams of the deleted notification are gone, those of another one remain |
| `Components/LiveChannelsTests` | Lists live streams with title and game; not ended ones and not those of a paused notification |

Setup of `TwitchNotificationServiceTests`: a `PenguApplicationFactory` with `RunsBot = true`, a server at the gateway stub, `Twitch` left `null` and `ConfigureTwitch` set to `TwitchServerStub.Configure`. `PenguApplicationFactory.ReplaceTwitch` then removes `EventSubService` and `TwitchEventService`, so nothing but the test takes the requests from `TwitchSignals`, while the lookup still reaches the stub (`ConfigureTwitch` is applied after the unreachable addresses). With `TwitchApplication` the running loop would take the requests first. Saving the credentials requests a reconciliation as well (`NotifySettingsSaved`), so the test takes the pending request before each change; otherwise the assertion for `UpdateAsync` would fail, and the request of an earlier change would hide a missing one.

## Out of scope

- Sending messages, the test message, showing `LastError`, and the bot permissions in the invitation: #10.
- Editing the message and closing it at the end of the stream: #11. After a pause the recorded stream with its message ID remains, and the reconciliation after resuming records an end that happened meanwhile.
- What happens to the message when a notification is deleted during its stream. The database deletes the recorded stream with the Discord channel and message ID, so #11 has nothing left to close, and neither #10 nor #11 has a criterion for it. This change sends no messages, so nothing is lost yet. See *Follow-up candidates*.
- Interactive components.

## Open questions

_None._

## Notes

- The first planner's run of `dotnet build -c Release` and the 118 tests without `Category=Integration` passed on 3f7e09c; since then only files in `squad/work/` changed. `docker info` fails here, so the integration tests have not run.
- Measured by the first planner with Discord.Net 3.20.2, a stubbed gateway and only the intent `Guilds`: `SocketGuild.CurrentUser.GetPermissions(channel)` works with the bot as the only member and follows `GUILD_MEMBER_UPDATE`; threads, voice and stage channels are `SocketTextChannel`; `GetChannelType()` tells them apart; without *Send Messages* the result also lacks *Mention Everyone*; the server without its channels and member exists between `READY` and `GUILD_CREATE`; the cache remains after a disconnect.
- Measured by the first planner with a static Blazor page on SDK 11.0.101: `InputSelect` writes `selected` only for options with a dynamic value; one form with several named submit buttons binds them to `int?` properties; `NavigateTo` in the handler answers 302; `NotFound()` answers 404 with the not found page; a textarea posts `\r\n`.
- Behavior the user sees that follows from the issue or the concept and is therefore not asked: a missing permission does not prevent saving; the overview shows name, title and game; paused channels are not listed as live; notifications stay editable without Twitch credentials.
- A display name in another script, for example Japanese, is not a login. `GET users` does not find it, so the message for an invalid name points to the address.
- Right after resuming, the overview can show a stream that ended during the pause until the reconciliation has run, normally for seconds.
- Deleting or pausing while the event loop records a stream needs no lock: a failed save is repeated or logged by the existing handling, and the next attempt finds no active notification.
- Not verified against Discord: that a message with Components V2 and external images needs no further permission such as *Embed Links*. #10 sends the first one and would show it.
- The limit of 500 characters does not guarantee that a message fits into the 4000 characters of Discord: a text that repeats `{title}` very often can exceed them. #10 handles a message that cannot be sent.
- For this revision nothing was built or run; the behavior of `PenguApplicationFactory`, `TwitchServerStub`, `TwitchSignals`, `TwitchSettingsService` and `TwitchEventService` that the new tests rely on was read in the code.
- The prompt and `00-lead.md` carried no intended solution or suspected cause.

## Revision

This plan replaces `02-planner.md` and is complete on its own. The previous revision replaced `01-planner.md`: the maintainer chose option A for all three questions.

| Answer | Addressed in |
|---|---|
| 1. Permissions checked in the selected channel | `TwitchPermissionCheck`, *Decisions*, *Discord surface*, concept 6.1, `TwitchPermissionCheckTests` |
| 2. Default text, required, at most 500 characters | `TwitchAnnouncementText`, `TwitchNotificationService`, *Messages*, concept 6.1, `TwitchAnnouncementTextTests`, `InvalidInputIsRejected` |
| 3. Confirmation before deleting | `Notifications.razor`, concept 6.1, `DeletingAsksForConfirmation` |

Added beyond the answers: how the length is counted (after converting the line breaks) and that a text of only white space counts as missing.

Findings of `03-plan-reviewer.md`:

| Finding | Addressed in |
|---|---|
| 1 (blocking). No test proves that editing stores changed values or that the validation applies to the edit page | New `EditedValuesAreStored` changes Discord channel, mention and text, including role to nobody. `InvalidInputIsRejected` and `OnlyOfferedValuesAreAccepted` now name both pages and assert that an invalid edit changes nothing. New `UpdatingKeepsOtherValues`. `UpdateAsync` names the stored columns, and editing has its own row under *Acceptance criteria* |
| 2 (blocking). No test fails when the repetition is left out | New `ChangesRequestRepeatedReconciliation` with a setup in which no background service takes the request; it covers the four changes, and that editing and a rejected add request nothing |
| 3 (note). `docs/discord.md` seems to contradict the warning | *Concept and documentation*: `docs/twitch.md` explains the warning, where to grant the permission, and why the invitation does not contain it yet |
| 4 (note). Closing the message after a deletion is not covered by #11 | *Out of scope* no longer assigns it to #11; recorded under *Follow-up candidates* |

Changed beyond the findings, because behavior of the plan had no test: `RemovedChannelIsNotReplaced` became `RemovedChannelOrRoleIsNotReplaced` and covers the role; `UnavailableListsAreShown` is new; `MissingCredentialsAreShown` also posts the form; the assertions of `TwitchNotificationServiceTests` have names of their own.

## Follow-up candidates

- **Login and display name are never refreshed.** `TwitchNotification.Login` and `DisplayName` are only written when a channel is added. Concept section 8 says that the login can change. After a rename at Twitch the events still arrive, because they use the user ID, but the list, the overview and the link to the stream keep the old name. The reconciliation could read `GET users?id=` and update both.
- **Deleting a notification during a stream loses its message.** Deleting a `TwitchNotification` cascades to `TwitchStreams`, which holds `DiscordChannelId` and `DiscordMessageId` of the announcement. Once #10 sends messages, the message of a deleted notification would show the stream as live forever. Adding the same channel again within 15 minutes of the start would announce the stream a second time, although concept 6.4 says "at most once", because the record that proves the first announcement is gone. #10 or #11 needs a rule for it, for example closing the message before deleting.
