Role: reviewer
Commit: ff10dd37527443e73ce931759400edfc2188bc4f
Verdict: findings

## Scope

Head `ff10dd3`, base `origin/main` `54f83a5`; repair delta against `65bad63`. The diff matches `06-implementer.md`, and the repair did not grow beyond its finding. The prompt carried no intended solution, suspected cause or hoped-for verdict.

"Local trial" below means: the built head started with the given connection string, or a throwaway copy of the head. The copy and the PostgreSQL 16 server used are deleted.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 2 | blocking | `src/Pengu/Infrastructure/Database/DatabaseServiceCollectionExtensions.cs`, `IsWellFormed`; `docs/architecture.md`, "Startup and database", step 1 | A malformed `Host` passes the validation and is then quoted in the log. Local trial: `Host=pengu:secretrest@database;Database=pengu` (credentials written as in a URL) stops the application with `The input string 'secretrest@database' was not in a correct format.` `NpgsqlConnectionStringBuilder` checks the port inside `Host` only in `PostProcessAndValidate`, which runs when a connection is constructed, so the exception comes from the migration service. This violates "never log secrets" in `AGENTS.md` and makes the new sentence "the message never quotes it" wrong. The message also does not name the variable. | Validate by constructing and disposing an `NpgsqlConnection`, which opens nothing, and add the case to `MalformedConnectionStringIsNotRevealed`. Local trial: with this, the input above, `Host=127.0.0.1:1,b:secretrest;Password=x` and a string without `Host` stop with the fixed text, and all 19 tests without Docker pass. |

The severity rests on the rule about secrets and the wrong sentence in the documentation. The input is an operator mistake, less likely than the one in finding 1.

## Previous findings

| # | State | Established by |
|---|---|---|
| 1 | closed | Local trial: `...;Password=ab;secretrest=1`, `...;secretrest` and invalid values of `Port`, `SSL Mode`, `Target Session Attributes`, `Channel Binding`, `Require Auth` and `Ssl Negotiation` stop with the fixed text and are not quoted. The malformed `Host` that remains is finding 2. |

## Further checks

- **Test is effective:** with the new validation disabled in the copy, all three cases of `MalformedConnectionStringIsNotRevealed` fail, for the reasons `06-implementer.md` gives.
- **Missing connection string:** still reports only that the variable is not set.
- **Valid connection string** (local trial): on a new database name the application creates the schema, `/health` and `/` answer `200`, and the log does not contain the password. A wrong password still stops with `28P01`, also without the password in the log.
- **`dotnet ef`** still works without a connection string: `migrations has-pending-model-changes` reports no changes.
- **Remaining limit in `06-implementer.md`** (the rest of a password forms a valid setting): agreed. Such a string is well-formed, the application cannot detect it, and `docs/operations.md` covers it.
- **Criteria:** the repair changes none of the results in `05-reviewer.md`. The deviation is listed and justified.

## Checks run

- `dotnet tool run reihitsu-format --check`: `0 of 36 file(s) need formatting. Skipped 2 generated file(s).`
- `dotnet build -c Release --no-incremental`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: `Failed: 0, Passed: 16, Skipped: 0, Total: 16`
- Docker is not available (`docker info` fails), so no integration test ran in this round. CI has to run them, including `ContainerImageTests` and everything against `postgres:18`.

## Follow-up candidates

_None._
