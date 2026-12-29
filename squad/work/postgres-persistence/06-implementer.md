Role: implementer
Commit: f652b51
Verdict: done

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Infrastructure/Database/DatabaseServiceCollectionExtensions.cs` | The validation on start also rejects a connection string that cannot be parsed, with a fixed text that names the variable | Finding 1 |
| `src/Pengu/Infrastructure/Database/DatabaseOptions.cs`, `docs/architecture.md` | Describe the malformed connection string | Finding 1 |
| `tests/Pengu.Tests/Infrastructure/Database/DatabaseOptionsTests.cs` | `MalformedConnectionStringIsNotRevealed` | Finding 1 |

## Deviations from the plan

- A malformed connection string now stops the application in the validation instead of the migration service. The operator still sees a stopped application, but the message no longer says which part is malformed.

## Tests

`DatabaseOptionsTests.MalformedConnectionStringIsNotRevealed` (unit, three cases): an unknown setting, a setting without a value, and an invalid value. It checks the whole exception including inner ones, because the host logs all of it.

Before the fix all three cases failed. The first and the third revealed the text (`Couldn't set secretrest`, `The input string 'secretrest' was not in a ...`). The second did not reveal it and failed only on the exception type (`ArgumentException`).

## Checks run

- `dotnet tool run reihitsu-format --check`: 0 of 36 files need formatting, 2 generated files skipped.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 16 passed, 0 failed.
- The built application, started with `Password=ab;secretrest=1`, stops with the fixed text, and its output does not contain `secretrest`. Without the variable it still reports only that the variable is not set.
- Docker is not available, so no integration test ran in this round.

## Repairs

| Finding | Result |
|---|---|
| 1 of `05-reviewer.md` | `fixed`: see above |

Remaining limit: when the rest of a password happens to form a valid setting, for example `Password=ab;Host=rest`, the connection string is well-formed. The application cannot tell this from an intended host, and the host name appears in the warning about an unreachable database. The recommendation in `docs/operations.md` to use only letters and digits covers this.

## Follow-up candidates

_None._
