Role: reviewer
Commit: b6ffe3770d946b3328f0456d87b7578164ab4711
Verdict: pass

## Scope

Full review of #7. Head `b6ffe3770d946b3328f0456d87b7578164ab4711`, compared with `origin/main` (`git diff origin/main...HEAD`). The production code is the one of `1ab3bd4`, which `04-implementer.md` describes; the later commits only change `squad/work/`.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 1 | note | `src/Pengu/Components/Pages/Settings.razor`, field `client-secret` | When "Enter the client secret." is shown, the field is not marked as invalid for assistive technology. `InputText` sets `aria-invalid="true"` on the client ID, the plain `input` of the secret does not, and its `aria-describedby` names only the status text. The message itself is visible. | Set `aria-invalid` when the field has a validation message. |

## Previous findings

_N/A._

## Checks run

Final checks:

- `dotnet tool run reihitsu-format --check`: 0 of 88 files need formatting.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 92 passed, 0 failed.
- `docker info` failed at first. With `/usr/bin/dockerd` started by hand, `dotnet test -c Release --no-build --filter "FullyQualifiedName!~ContainerImageTests"`: 116 passed, 0 failed, 0 skipped. This includes the integration tests with PostgreSQL and the pinned browser image. The daemon was stopped and its data removed afterwards.
- The 5 tests of `ContainerImageTests` fail in the sandbox, because `dotnet restore` fails while the image is built. A `docker build --target build` of `origin/main` fails at the same step: `NU1301`, the certificate chain of `api.nuget.org` ends in an untrusted root inside the container. The failure is therefore not caused by this change, which touches neither the `Dockerfile` nor a project file. CI has to show their result.

Criteria:

| Criterion of #7 | Result |
|---|---|
| Used without a restart, still there after one | Holds. The service reads the database on every call; `SavedCredentialsApplyImmediatelyAndSurviveRestart` uses a second application on the same database. |
| Encrypted, only shown as set, empty field keeps it | Holds. `SecretIsEncrypted`, `SecretIsNotRevealed`, `EmptySecretKeepsStoredOne` (service and page). |
| 360 pixels without horizontal scrolling | Holds. `PagesFitNarrowScreen` measures every page; a screenshot of the measured file showed all pages readable, with a name of 32 wide characters. |

Effectiveness of the tests, each checked with one temporary change in a scratch clone:

| Change | Failing tests |
|---|---|
| Store the secret in plain text | `SecretIsEncrypted` |
| Write the posted secret into the field | `SecretIsNotRevealed` |
| Let an empty secret overwrite the stored one | `EmptySecretKeepsStoredOne` (service and page) |
| Show the links to every signed-in user | `OtherUsersSeeAccessDeniedPage`, `AdministratorSeesNavigation` |
| Give the fields a fixed width of 25rem | `PagesFitNarrowScreen` ("The page /settings is 416 pixels wide.") |

Requests beyond the tests, sent to the application with credentials already stored:

- An empty client ID, with and without a new secret, is rejected and changes nothing.
- A client ID with HTML characters is encoded in the page.
- A `POST` without an antiforgery token is answered with 400, an anonymous one leads to the sign-in; both change nothing.
- The collected log contained none of the entered secrets.

Read without a finding: the deviations listed in `04-implementer.md` (all justified; the maintainer's two answers are followed), migration and model snapshot, documentation against `docs/concept.md` 4.2, 5, 7 and 8, scope and hygiene of the diff.

## Follow-up candidates

_None_ beyond the one in `02-planner.md` (stored Twitch credentials cannot be removed on the settings page).
