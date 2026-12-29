Role: implementer
Commit: 1ab3bd43f09c15b0b252e53abab1d142ad276b4b
Verdict: done

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Infrastructure/Database/Setting.cs`, `PenguDbContext.cs`, migration `AddSettings` | Table `Settings` with key and value | Settings survive a restart |
| `src/Pengu/Features/Twitch/TwitchSettingsService.cs`, `TwitchSettingsStatus.cs`, `TwitchCredentials.cs`, `TwitchSettingsErrors.cs`, `TwitchServiceCollectionExtensions.cs`, `src/Pengu/Program.cs` | Reads the database on every call, encrypts the secret, decides what is missing | Used without a restart; secret encrypted; empty field keeps it |
| `src/Pengu/Components/Pages/Settings.razor`, `Settings.razor.cs`, `SettingsInput.cs` | Static form for the client ID and the client secret | The page only shows whether a secret is set |
| `src/Pengu/Components/Layout/MainLayout.razor`, `_Imports.razor` | Links Overview, Twitch and Settings, only for administrators | Scope: navigation |
| `src/Pengu/Components/Pages/Home.razor`, `Home.razor.cs` | Title and heading "Overview" | Scope: overview page |
| `src/Pengu/Features/Twitch/Notifications.razor` | Page with "Notifications cannot be managed yet." | Maintainer answer |
| `src/Pengu/wwwroot/app.css` | Styles of the links and the form, breaking of long words | 360 pixels |
| `docs/architecture.md`, `docs/operations.md`, `README.md` | As listed in the plan | |

## Deviations from the plan

- `SaveAsync` takes a nullable client ID and returns the flags enum `TwitchSettingsErrors` (new file). The service so decides both rules (note 1 of `03-plan-reviewer.md`), and an empty form shows both messages at once. `[Required]` and `DataAnnotationsValidator` are therefore not used. The texts are those of the plan.
- The links are in an element with the class `sections`.
- New test helper `tests/Pengu.Tests/Components/SettingsForm.cs`, shared by `SettingsPageTests` and `PageWidthTests`. It and `SettingsPageTests` parse HTML with AngleSharp, which comes with the existing bUnit package.
- Note 4 of the plan review (reloading after saving sends the form again) is kept as planned.

## Tests

- New: `TwitchSettingsServiceTests` (the planned tests, plus `IncompleteInputIsNotStored`; `IncompleteCredentialsAreNotReturned` also covers only one stored value, note 2), `SettingsPageTests`, `PageWidthTests`, `MainLayoutTests`.
- Changed: `HomeTests.ShowsBotStatus` asserts the heading. `SignInTests.AdministratorsReachStartPage` and `OtherUsersSeeAccessDeniedPage` assert the presence and absence of the links with the real policy (note 3).
- The tests were written before the production code, but not run against the old code, because they do not compile without the new types.
- .NET 11 renders an empty, hidden `validation-message` for a field without an error, so `IncompleteInputIsRejected` only reads the visible ones.
- `PageWidthTests` was checked by temporarily removing the `overflow-wrap` rules from `app.css`: it failed with "The page /twitch is 522 pixels wide."

## Checks run

- `dotnet tool run reihitsu-format --check`: 0 of 88 files need formatting.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --filter "Category!=Integration"`: 92 passed, 0 failed.
- `dotnet test -c Release --filter "FullyQualifiedName!~ContainerImageTests"`: 116 passed, 0 failed. This includes the integration tests with PostgreSQL and the pinned browser image through Testcontainers.
- Docker: `docker info` failed at first, but `/usr/bin/dockerd` is installed. It was started by hand with its data in the scratch directory, and stopped and removed afterwards.
- Not passed here: the 5 tests of `ContainerImageTests`. The build of the image fails at `dotnet restore` inside the container (exit code 1); the cause was not examined. This change does not touch the `Dockerfile` or the packages. CI has to show their result.
- The pages were also looked at in a screenshot at 360 pixels.

## Repairs

_N/A._

## Follow-up candidates

_None_ beyond the one in `02-planner.md`.
