# Pengu – Agent Instructions

These are the repository instructions for every agent and every contributor. Agent-specific files such as `CLAUDE.md` import this file and add only what applies to that one agent.

## Project

Pengu is a self-hosted multi-purpose Discord bot with a web interface. The bot (Discord.Net) and the web interface (Blazor Web App) run in one ASP.NET Core application.

[`docs/concept.md`](docs/concept.md) is the single source of truth for scope, architecture and domain rules. Read the sections an issue references before working on it. When an implementation has to deviate from the concept, update the concept in the same pull request.

## Language

The repository language is English. Everything must be in English: code, identifiers, comments, documentation comments, documentation, commit messages, issues, pull requests and review comments. The same applies to everything a user sees: the web interface, commands, replies and notifications. There is no localization.

## Build, test and format

```shell
dotnet tool restore
dotnet build -c Release
dotnet test -c Release
dotnet tool run reihitsu-format --force -- <changed-path-1> [<changed-path-2> ...]
dotnet tool run reihitsu-format --check
```

- Run `reihitsu-format` over the changed paths before running tests and before committing. Always pass `--force`; without it the tool waits for confirmation when more than 25 files would change.
- `--check` verifies the formatting without writing changes and exits with code 1 if a file is not formatted. CI runs it over the whole repository.
- The build must be free of warnings. Warnings are treated as errors.
- NuGet audit advisories of low and moderate severity (`NU1901`, `NU1902`) stay warnings so that a newly published advisory does not break every build at once; fix them promptly. High and critical advisories (`NU1903`, `NU1904`) fail the build.
- Integration tests use Testcontainers (Docker) and carry the trait `Category=Integration`. Where Docker is not available, run `dotnet test --filter "Category!=Integration"`; CI runs all tests.

## Database migrations

Every change of the model in `PenguDbContext` needs a migration. Create it with a name that describes the change:

```shell
dotnet tool restore
dotnet restore
dotnet ef migrations add <Name> --project src/Pengu --output-dir Infrastructure/Database/Migrations
dotnet tool run reihitsu-format --force -- src/Pengu/Infrastructure/Database/Migrations
```

- The command needs neither a database nor a connection string.
- `.editorconfig` marks the folder as generated code, so the analyzer skips it. The formatter does not, so new migrations have to be formatted; otherwise leave the generated files as they are.
- Never edit or remove a migration that is on `main`; add a new one instead.
- `MigrationTests.ModelMatchesMigrations` fails when a migration is missing.
- The application applies pending migrations on startup.

## Workflow expectations

- Work on a branch and open a pull request; never push to `main` directly.
- Do not consider a change complete until all relevant tests pass and the formatter reports no changes.
- Add tests for every feature and every bug fix. For bug fixes, reproduce the bug in a test first.
- Fill in the pull request template (`.github/pull_request_template.md`) and delete optional sections that do not apply. Keep pull request descriptions concise, link the issue explicitly (for example `Closes #12`) and do not list locally executed tests; CI reports them.
- Source carries no `TODO` comments. Unfinished work becomes a follow-up issue.
- Source code, comments and identifiers never reference issue or pull request numbers. State the behavior or constraint instead.

## Development process (squad)

Issues are implemented by the squad described in [`squad/README.md`](squad/README.md): `/squad <issue> [<issue> ...]` makes the session agent the lead ([`squad/lead.md`](squad/lead.md)), which delegates to four roles (planner, plan reviewer, implementer and reviewer) and opens the pull request. The role files under `squad/roles/` are agent-neutral; `.claude/` and `.opencode/` hold a thin wrapper per role and the `/squad` command for Claude Code and OpenCode.

## Code style (Reihitsu)

`Reihitsu.Analyzer` enforces the code style and `reihitsu-format` (`Reihitsu.Cli`) applies the layout rules. The full rule list is in the [Reihitsu rules documentation](https://github.com/thoenissen/Reihitsu/tree/main/documentation/rules). Rules that commonly surprise:

- Every type and member, including private ones, has an XML documentation comment (`RH8001`–`RH8036`); summaries span three lines (`RH8305`).
- Razor components must not use `@code` or `@functions` blocks (`RH2109`); put the logic in a code-behind file (`Component.razor.cs`).
- Classes and structs must not use parameterized primary constructors (`RH2102`, `RH2103`).
- Members are grouped in regions (`RH7305`, `RH7309`).
- One top-level type per file (`RH7002`), the file name matches the type name (`RH4001`), file-scoped namespaces (`RH7003`).
- No nested types (`RH2101`–`RH2108`).
- No expression-bodied methods, constructors or operators (`RH3202`, `RH3203`, `RH3205`); get-only properties use an expression body (`RH3209`).
- No logical not operator; compare with `false` instead (`RH3001`).
- No `using` declarations; use `using` statements (`RH7004`).
- `string.Empty` instead of `""` (`RH3003`).
- C# files must not end with a newline (`RH5603`).

## Architecture conventions

- **One application**: `src/Pengu` contains the bot and the web interface, `tests/Pengu.Tests` their tests. Do not add a project unless the concept calls for it.
- **Feature folders**: organize code by feature (`Features/General`, ...), not by technical layer. A feature holds its interaction modules, pages and services. Cross-cutting code lives in `Infrastructure`, the layout and the general pages in `Components`.
- **Thin entry points**: interaction modules and Razor components only translate between Discord or the browser and the services of their feature. The logic lives in services, which are testable without Discord.
- **Commands**: use slash commands and components (`InteractionModuleBase<SocketInteractionContext>`), not text commands. Modules are discovered automatically. Restrict commands that change settings or moderate with `DefaultMemberPermissions` and `RequireUserPermission`.
- **Gateway events**: handlers must not block the gateway. An interaction has to be answered within three seconds; defer it when the work can take longer.
- **Intents and permissions**: request only the gateway intents and bot permissions a feature needs, and document them in [`docs/discord.md`](docs/discord.md). A privileged intent is a maintainer decision.
- **Web interface**: pages are rendered statically on the server; enable `InteractiveServer` only for the components that need it.
- **Configuration**: only the settings listed in the concept come from environment variables. Every other setting is stored in the database and edited in the web interface. Do not introduce new environment variables.
- **Database**: PostgreSQL with Entity Framework Core. Every model change comes with a migration.
- **Twitch**: changes arrive through an EventSub conduit over an outgoing WebSocket connection. Do not poll the Twitch API to detect them.

## Security

- Never commit secrets, credentials, tokens or keys. Use `dotnet user-secrets` for local development.
- Never log secrets or show them in the web interface. Secrets stored in the database are encrypted with ASP.NET Core Data Protection.
- The web interface is reachable from the internet. Every page and endpoint requires an administrator unless the concept lists it as public.
- Check permissions on the server for every command and page; hiding a control is not a permission check.
- Text from users that the bot repeats must not trigger mentions: pass `AllowedMentions.None` or an explicit list.
- The repository is public: do not add environment-specific information (host names, domains, IP addresses, server or user IDs, personal infrastructure details). Use `example.com` placeholders in documentation.
