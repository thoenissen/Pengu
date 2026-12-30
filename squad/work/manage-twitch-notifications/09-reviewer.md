Role: reviewer
Commit: cd60200bc19f4d2112e3d2f2082010d1b77d7fe6
Verdict: pass

## Scope
Repair delta `f99802da40667d2d9a017cbdff3c3d58ed84c59c..cd60200bc19f4d2112e3d2f2082010d1b77d7fe6` and what it reaches, against `origin/main`. The checkout is this SHA, the tree was clean, and the delta is what `08-implementer.md` describes. The repair did not grow beyond the three findings: one new class, one changed element and one comment in the editor, two documents, tests. The service, the pages and the documentation of the whole change were also read again. The prompt carried no intended solution, suspected cause or hoped-for verdict.

## Findings
| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|

_None._

## Previous findings
- `#1`: closed. `AnnouncementTextArea` renders one more line break at the start, so the stored value survives an unchanged save and the form shown again after an error. The value that is sent is not changed. Checked with the tests, with two mutations and in Chrome (below).
- `#2`: closed. `docs/discord.md` has a row for the Twitch notifications with `Guilds` and no bot permissions; both agree with the code.
- `#3`: closed. `docs/architecture.md` and the comment in `NotificationEditor.razor` name the completely literal option. The statement agrees with the check of the two variants in `07-reviewer.md`, which was not repeated.

The two deviations in `08-implementer.md` (`docs/discord.md`, the new file) are listed and justified.

## Checks run

In the repository:

- `dotnet tool run reihitsu-format --check`: `0 of 177 file(s) need formatting.`
- `dotnet build -c Release --no-incremental`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: `Failed: 0, Passed: 188`. Docker is not available (`docker info` fails), so the integration tests did not run in their real form.

In a temporary copy outside the repository, with a local PostgreSQL 16.16 (password check on) instead of the container `postgres:18`, the installed Chrome instead of the browser container in `PageWidthTests`, and the analyzers off:

- All tests except `ContainerImageTests`: `Failed: 2, Passed: 337`, of which 3 are the probe below. The failures are `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy` and `DatabaseMigrationTests.StartWaitsForDatabase`, which start a container themselves (`DockerUnavailableException`). `PageWidthTests` passed.
- Probe: the editor page as the application renders it, on opening and after a validation error, loaded in Chrome. The form data and the value of the text area equal the stored text for `Hello`, `\nHello` and `\n\nHello\n\n` (line breaks compared as `\n`).
- Mutation, `InputTextArea` in the editor again: the three cases of `EditorKeepsSurroundingLineBreaks` fail.
- Mutation, `AnnouncementTextArea` without the additional line break: the same three and two cases of `AnnouncementTextAreaTests.RenderedValueIsKept` fail.

No test was weakened, skipped or deleted by the repair.

Not verified: `ContainerImageTests`; the two tests that start a container of their own; the real images `postgres:18` and the browser; anything against the real Discord or Twitch, including the status 400 of Twitch for a malformed login.

## Follow-up candidates
_None_ beyond the two that `00-lead.md` already lists.
