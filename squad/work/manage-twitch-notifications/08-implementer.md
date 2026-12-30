Role: implementer
Commit: c74bddcacea881152159c180af297337d6daea87
Verdict: done

## Changes
| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Features/Twitch/AnnouncementTextArea.cs` | New: `InputTextArea` that renders its value with an additional line break at the start, which HTML ignores | Finding 1 |
| `src/Pengu/Features/Twitch/NotificationEditor.razor` | The text uses `AnnouncementTextArea`; the comment on the options is exact | Findings 1 and 3 |
| `docs/architecture.md` | *Twitch pages*: exact statement on literal options; reason for `AnnouncementTextArea` | Findings 1 and 3 |
| `docs/discord.md` | Row for the Twitch notifications: `Guilds`, no bot permissions | Finding 2 |

## Deviations from the plan
- `docs/discord.md` changes although the plan leaves it unchanged; `00-lead.md` decided this. The bot permissions stay "none".
- `AnnouncementTextArea` is a file that the plan does not name.

## Tests
- `NotificationPagesTests.EditorKeepsSurroundingLineBreaks` (integration, three texts): saves unchanged, then submits with a missing Discord channel and saves from the page shown again; the stored values stay the same. Before the fix all three failed, for example expected `\n\nHello`, actual `\nHello`.
- `AnnouncementTextAreaTests.RenderedValueIsKept` (no Docker needed, seven values): static rendering, read back with an HTML parser. With the override returning the plain value, the two texts that start with `\n` fail.
- `NotificationPagesTests.AddNotificationAsync` has an optional parameter for the text. No test was weakened.

## Checks run
In the repository:

- `dotnet tool run reihitsu-format --check`: `0 of 177 file(s) need formatting.`
- `dotnet build -c Release --no-incremental`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --filter "Category!=Integration"`: `Failed: 0, Passed: 188`. Docker is not available, so the integration tests did not run here.

In a temporary copy, with a local PostgreSQL 16 instead of the container `postgres:18` and the analyzers off:

- All tests except `ContainerImageTests` and `PageWidthTests`: `Failed: 2, Passed: 333`. The failures are `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy` and `DatabaseMigrationTests.StartWaitsForDatabase`, which start a container themselves (`DockerUnavailableException`).

In the installed Chrome, with a handwritten page and not the application: a text area whose content is `&#xA;&#xA;Hello` has the form data `\nHello`; with `&#xA;Hello` it is `Hello`.

Not run: `ContainerImageTests`; `PageWidthTests` after this change (the element, its attributes and the styles are the same); the editor of the application in a real browser; anything against the real Discord or Twitch.

## Repairs
| # | State | How |
|---|---|---|
| 1 | fixed | The line break at the start is preserved, as `00-lead.md` decided, both on saving unchanged and when the form is shown again |
| 2 | fixed | Row in `docs/discord.md` |
| 3 | fixed | `docs/architecture.md` and the comment now say that a completely literal option is never marked. The reviewer's check of the two variants was not repeated |

## Follow-up candidates
_None_ beyond the two that `00-lead.md` already lists.
