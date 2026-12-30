Role: reviewer
Commit: f99802da40667d2d9a017cbdff3c3d58ed84c59c
Verdict: findings

## Scope
Full review of `f99802da40667d2d9a017cbdff3c3d58ed84c59c` against `origin/main` (`git diff origin/main...HEAD`). The checkout is this SHA, the tree was clean, and the diff is what `06-implementer.md` describes. The prompt carried no intended solution, suspected cause or hoped-for verdict.

## Findings
| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 1 | blocking | `src/Pengu/Features/Twitch/NotificationEditor.razor` (`InputTextArea id="text"`), `TwitchNotificationService.Validate` | A text that starts with a line break silently loses it. Input: store `\n\nHello`, open the editor, save without a change; the database then holds `\nHello`, and every further save removes one more. The same happens when the form is shown again after a validation error. HTML ignores the first line break after `<textarea>`, and the page renders the value directly after the tag. Concept 6.3 puts the text behind the mention, so a leading line break is a plausible input (text on the line below the mention). It breaks the plan's rule that saving an unchanged editor stores the same values; `EditorKeepsStoredValues` only uses a text without a leading line break. Reproduced with a probe test in a copy; Chrome drops the line break as well, also in the submitted form data | Either render the value so that the first line break survives, or define that surrounding white space of the text is removed on saving. Cover it with a test that starts with a line break |
| 2 | note | `docs/discord.md`, *Required intents and permissions* | The table names `Guilds` only for `/ping`. The selection of channels and roles now needs this intent too, and `AGENTS.md` wants the intents of a feature documented there. No new intent is requested, and the approved plan left the file unchanged because of the permissions, so it does not block | Add a row for the Twitch notifications: `Guilds`, no bot permissions yet |
| 3 | note | `docs/architecture.md` (*Twitch pages*), comment in `NotificationEditor.razor` | "only marks an option as selected when its value is dynamic" is not exact. An option with a literal value and a dynamic label is marked as well; only a completely literal `<option>` is not (checked with both variants) | Say that a completely literal option is not marked |

## Previous findings
_N/A._

## Checks run

In the repository:

- `dotnet tool run reihitsu-format --check`: `0 of 175 file(s) need formatting.`
- `dotnet build -c Release --no-incremental`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --filter "Category!=Integration"`: `Failed: 0, Passed: 181`. Docker is not available (`docker info` fails), so the integration tests did not run in their real form.

In a temporary copy outside the repository, with a local PostgreSQL 16 (password check on) instead of the container `postgres:18`, the installed Chrome instead of the browser container, and the analyzers off:

- All tests except `ContainerImageTests`: `Failed: 2, Passed: 324`. The output that was kept names `DatabaseMigrationTests.StartWaitsForDatabase` (`DockerUnavailableException`). The name of the second one was cut off; `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy` also starts a container and is the one `06-implementer.md` reports.
- The new integration tests, `ServerDirectoryProviderTests` and `PageWidthTests` were run again on their own: `Failed: 0, Passed: 34`.
- Mutations, each detected by at least one test: `MentionRoleId` not stored on editing; paused notifications listed as live; reconciliation requested without repetition; no request after deleting; no filter by channel type; completely literal `@everyone` option.
- `PageWidthTests` with the delete confirmation unfolded: passed; the pages were also looked at in a screenshot.
- Probes: a button value that is no number and a post without a button lead back to the list; a post without the antiforgery token is answered with 400; an invalid post to a deleted notification shows the editor with its message.

Criteria: every acceptance criterion of #9 holds in the code and has a test that asserts it. The deviations in `06-implementer.md` are justified.

Not verified: `ContainerImageTests`; the tests that start a container of their own; the real images `postgres:18` and the browser; anything against the real Discord or Twitch, including the status 400 of Twitch for a malformed login.

## Follow-up candidates
_None_ beyond the two that `00-lead.md` already lists.
