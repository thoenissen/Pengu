Role: implementer
Commit: 385b370d0b941de6b1729eb5ed7aed93016d1871
Verdict: done

## Changes
| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Infrastructure/Bot/ServerDirectoryProvider.cs`, `ServerDirectory.cs`, `ServerChannel.cs`, `ServerRole.cs`, `BotServiceCollectionExtensions.cs` | Text and announcement channels with the permissions of the bot, and roles, from the gateway cache | Only text and announcement channels are offered |
| `src/Pengu/Features/Twitch/Api/TwitchApiClient.cs`, `TwitchUser.cs` | `GetUserAsync` | Channel is found; unknown channel is rejected |
| `src/Pengu/Features/Twitch/TwitchChannelName.cs` | Login name from a name or an address | Channel is found by its name or address |
| `src/Pengu/Features/Twitch/TwitchAnnouncementText.cs` | Placeholders, default text, highest length | Unknown placeholder is rejected |
| `src/Pengu/Features/Twitch/TwitchPermissionCheck.cs` | First missing permission | Missing permission is shown |
| `src/Pengu/Features/Twitch/TwitchNotificationService.cs`, `TwitchNotificationInput.cs`, `TwitchNotificationErrors.cs`, `TwitchLiveChannel.cs`, `TwitchServiceCollectionExtensions.cs` | Validation, add, edit, pause, delete, live channels; requests the repeated reconciliation | Already configured channel is rejected; pausing, deleting and resuming reach Twitch |
| `src/Pengu/Features/Twitch/Notifications.razor(.cs)`, `NotificationEditor.razor(.cs)`, `_Imports.razor`, `src/Pengu/wwwroot/app.css` | List and editor as static forms | All; missing credentials link to the settings |
| `src/Pengu/Features/Twitch/LiveChannels.razor(.cs)`, `src/Pengu/Components/Pages/Home.razor(.cs)` | Live channels on the overview | Scope: overview |
| `docs/concept.md`, `docs/architecture.md`, `docs/twitch.md`, `README.md` | As planned; `docs/twitch.md` and the link text in `README.md` also mention the live channels and the notifications | Documentation |

## Deviations from the plan
- Notes 5 and 6 of `05-plan-reviewer.md` are applied: `SimultaneousAddsStoreOneNotification` holds both calls at the `INSERT` with a `Barrier` and asserts that both met there; `NotificationPagesTests` and `LiveChannelsTests` are in `tests/Pengu.Tests/Features/Twitch`.
- The editor calls `NotFound()` for an unknown ID on every method except `POST`. With `NotFound()` on `POST` the form is not rendered, and saving a notification that was deleted meanwhile was answered with 400 and a technical text (observed). It now leads to the list, in line with "is then no failure" in the plan. `UnknownNotificationIsNotFound` covers it.
- Texts the plan left open: the empty options are *Select a channel* and *Select a mention*; the list says *No channel is configured.*, *Unknown*, *Unknown role*, *The Discord channel does not exist anymore. Select another one.*, *The mentioned role does not exist anymore. Select another one.* and *The bot lacks the permission <name> in this Discord channel.*; the editor has a *Cancel* link.
- `TwitchApplication` has the property `Server` instead of a switch: setting it runs the bot with this server. New test helpers: `DiscordStubServer`, `NotificationForm`, `PenguApplicationFactory.WaitForServerAsync`.
- `PageWidthTests` also stores a live stream with a long title and game, so that the overview is measured with content.

## Tests
- New unit tests: `TwitchChannelNameTests`, `TwitchAnnouncementTextTests`, `TwitchPermissionCheckTests`, `ServerDirectoryProviderTests`, `TwitchApiClientTests.UserIsFoundByLogin` and `.UnknownLoginHasNoUser`.
- New integration tests: `NotificationPagesTests`, `TwitchNotificationServiceTests`, `LiveChannelsTests`, with the test names of the plan.
- Changed: `ApplicationTests.StartPageShowsBotStatus`, `HomeTests`, `EndpointAccessTests` (number for an `:int` parameter, asserts `/twitch/1`), `PageWidthTests`, `DiscordGatewayStub`, `TwitchServerStub`, `TwitchApplication`.
- The tests were written together with the code, not seen failing before it. Checked by mutation: without the handling of the unique violation, `SimultaneousAddsStoreOneNotification` fails with `23505`.

## Checks run
- `dotnet tool run reihitsu-format --check`: `0 of 175 file(s) need formatting.`
- `dotnet build -c Release --no-incremental`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --filter "Category!=Integration"`: `Failed: 0, Passed: 181`
- Docker is not available, so the integration tests did not run in the repository in their real form. They ran in a temporary copy outside the repository, in which `PostgresFixture` used a local PostgreSQL 16.16 instead of the container `postgres:18`, `PageWidthTests` used the installed Chrome 159 instead of the container, and the analyzers were off. The filter excluded `ContainerImageTests` and `DatabaseMigrationTests`. Result: `Failed: 1, Passed: 322`; the failure is `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`, which starts a container itself (`DockerUnavailableException`). The new integration tests and `ServerDirectoryProviderTests` passed four more times in a row.
- Not run in any form: `ContainerImageTests`. Not passed here: the two `DatabaseMigrationTests` that need a container or a password check (`StartWaitsForDatabase`, `WrongPasswordStopsApplication`; the local server accepted every password), and `StoppedDatabaseIsUnhealthy`. This change does not touch what they test.
- Not verified: anything against the real Discord or Twitch, including the status 400 of Twitch for a malformed login.

## Repairs
_N/A._

## Follow-up candidates
_None_ beyond the two that `00-lead.md` already lists.
