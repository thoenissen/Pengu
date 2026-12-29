Role: plan-reviewer
Commit: ca6279394b343e2473a6eed71f6b92f6f97339f6
Verdict: approve

Statements marked *(tried)* were checked in a throwaway copy of the repository with a minimal implementation of the plan, against a local PostgreSQL 16 with password authentication. The copy and the database are deleted. Docker is not available in this sandbox, so nothing was checked in a container.

## Findings

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 1 | note | Approach, decision 5 (health check with its own connection) | `/health` is anonymous and reachable from the internet, and the plan opens one unpooled connection per request without a limit. Many simultaneous requests use up the connections of the server. `/health` then reports a false `503`, and the application competes for the same connections. Every failed check is also logged as an error with a stack trace. | *(tried)* Three rounds of 500 simultaneous requests: 1325 answered `200`, 175 answered `503` with `53300: sorry, too many clients already`. 300 requests with 150 at a time all answered `200`. | Limit the check to one connection at a time, for example by letting simultaneous requests share the running check. Keep the unpooled connection and the five-second timeout; the plan's reasons for them stand. |
| 2 | note | Tests, `Hosting/ApplicationTests` | All three tests move to the integration tests because a page needs a Data Protection key. Two of them need no database, so page rendering would lose its test where Docker is missing, which includes the squad's sandbox. | *(tried)* With the migration service removed, a closed database port and `UseEphemeralDataProtectionProvider()` in the test services, `/` answers `200` and `/unknown` answers `404`. | Keep `StartPageShowsBotStatus` and `UnknownPathShowsNotFoundPage` as unit tests this way. Only `HealthEndpointIsHealthy` needs a database. |
| 3 | note | Tests, `DatabaseMigrationTests.StartWaitsForDatabase` | The plan does not say how the test notices the first failed attempt. A fixed delay would make it slow or unreliable. The start through `WebApplicationFactory` also blocks its caller. | The plan's test table; the factory starts the host synchronously in `CreateClient` and `Services`. | Observe the logged warning with a test logger provider, and run the start on another task with a time limit. |
| 4 | note | Concept and documentation, `AGENTS.md` | On a fresh clone the migration command fails until the packages are restored. | *(tried)* `dotnet ef migrations add` before a restore ends with `NETSDK1004`; after a restore it works without a connection string. | Name `dotnet tool restore` and `dotnet restore` as prerequisites in the migrations section. |

## Previous findings

_N/A._ This is the first plan review of the run.

## Maintainer questions

_None._

## Checked

- **Coverage:** all five criteria of #5 have a named test, and every scope item is in the plan. What is left out is stated: the Discord settings (#6), the entities (#7, #8) and encryption of the keys at rest. #5 has no comments.
- **Premise, code:** `Program.cs`, `HealthCheckExtensions`, `BotService`, the project and package files, the existing tests, the `Dockerfile` and `ci.yml` are as the plan describes them. #5 names no dependency.
- **Premise, startup** *(tried)*:
  - Without a connection string the process exits with code 134 and the log names `ConnectionStrings__Database`.
  - A wrong password stops it at once with `PostgresException` `28P01`.
  - With a closed port it logs one warning every five seconds, never logs that it listens, and can be stopped.
  - On a missing database it creates database and schema, then answers `200` on `/health` and `/`.
- **Premise, code style** *(tried)*: with the `.editorconfig` section the build has no warnings. Without it the migration fails with exactly the six rules the plan lists. The formatter skips the designer file and the snapshot.
- **Not checked:** that the Design package stays out of the publish output, the behavior against a frozen or restarted database, the warning `MSB3277`, the backup and restore sequence, and the Kerberos library in the chiseled image. The first four rest on the planner's own trial; the last is for the container image test in CI.
- **Concept:** agrees with sections 3, 4.1, 8 and 9. The message that names every missing variable is complete once #6 adds the other settings; the plan says so.
- **Conventions:** the code belongs in `Infrastructure`, the model change has a migration, and there is no new environment variable beyond concept 4.1, no intent and no bot permission. `/health` is public according to concept 5, and its response body stays the plain status. The analyzer exemption was approved by the maintainer (`00-lead.md`).
- **Tests** *(tried)*: the assertions planned for `MissingConnectionStringStopsApplication`, `WrongPasswordStopsApplication`, `UnreachableDatabaseIsUnhealthy`, `RestartedApplicationReusesKeys` and `ModelMatchesMigrations` pass against the minimal implementation, the factory's connection string overrides the environment variable, and the exception types are the ones the plan names. By reading: `RestartedApplicationReusesKeys` fails without the keys in the database, because it checks the table. The container tests could not be run.
- **Simplicity:** no unneeded abstraction or setting. `Microsoft.EntityFrameworkCore.Relational` is only a version pin. Findings 1 and 2 are the only places where I would do it differently.
- **Open questions:** both questions of `01-planner.md` are answered in `00-lead.md`, and the plan follows option A for both. No other maintainer decision is taken silently; stopping on a wrong password is stated in the plan and in the planned documentation.
- **Prompt:** it carried no intended solution, suspected cause or hoped-for verdict.

## Follow-up candidates

_None._
