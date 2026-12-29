Role: reviewer
Commit: d0aeff6f5fb3307951dba6dc19405cb3ae3acee7
Verdict: pass

One issue: #6. The prompt carried no intended solution; the maintainer's two chat answers came along as background and match `00-lead.md`.

## Scope

Full review of `d0aeff6` against `origin/main` (`4c20837`). The checkout is the named SHA, and the diff is what `06-implementer.md` describes; after `7ee36fb` only files in `squad/work/` changed.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 12 | note | `src/Pengu/Infrastructure/Access/AdministratorService.cs` (class remarks, `CheckAsync`), `DiscordAuthenticationHandler.SetClientIdAsync` | The remarks say that nobody can exhaust the rate limit of the bot. This does not hold while Discord rejects or fails the requests, because failures are not reused. Measured with the stub: with 401, 200 anonymous requests to `/sign-in/discord` sent 200 requests to Discord, and 200 to `/sign-in/callback` another 200; with 401, 403 or 502, 200 page requests of a signed-in user without the permission sent 200 requests. Discord documents a temporary block of an IP address after 10,000 answers with 401, 403 or 429 in ten minutes (not tried). Somebody could thereby prolong an outage caused by a revoked token. It does not block: the bot is out of order in this state anyway, simultaneous checks of a user still share a request, and the approved plan asks for a new request after a failure | Reuse a failure for a few seconds, for the client ID as well, or limit the remark to answered checks |

No blocking finding.

### Criteria

| # | Holds | Proved by |
|---|---|---|
| 1 | yes | `SignInTests.AdministratorsReachStartPage`, `OtherUsersSeeAccessDeniedPage`, `ServerAdministratorSourceTests` |
| 2 | yes; the upper bounds are 2 min 20 s and 4 min 20 s, recalculated from the code | `AdministratorServiceTests`, `SignInTests.LostPermissionEndsAccess`, `AccessMonitoringTests`, `AccessOptionsTests` |
| 3 | yes | `EndpointAccessTests` in Development and Production |
| 4 | yes; also when another setting is malformed, the output holds one message with all missing names (tried with four combinations) | `RequiredSettingsTests` |
| 5 | yes | `SecretsTests`, `DiscordOptionsTests` |

The scope items (commands and interactions of the configured server only, no state for a missing token, documents) and both answers of the maintainer are met. The deviations listed by the implementer are internal and justified; no unlisted one was found.

## Previous findings

_N/A._ This is the first review of the change. Of the plan review: #9 and #10 are followed, see the removals below; #11 was accepted by the lead.

## Checks run

- `dotnet tool run reihitsu-format --check`: `0 of 73 file(s) need formatting.`
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --filter "Category!=Integration"`: 84 passed, 0 failed, 0 skipped.
- `dotnet ef migrations has-pending-model-changes`: no changes.

In a copy outside the working tree, which is deleted, each of these changes was made alone. The named tests failed, and the unchanged copy passed with 84 tests:

| Change | Failing tests |
|---|---|
| `AccessMonitoringMiddleware` removed (#9) | `LostPermissionEndsConnection`, `UnansweredRequestsEndConnection`, no other |
| Limit of the request removed | `UnansweredRequestsEndConnection`, `UnansweredRequestEndsWithinLimit` (3 cases) |
| *Manage Server* instead of *Administrator* | `PermissionDecides`, `OtherUsersSeeAccessDeniedPage`, `ConnectionWithoutPermissionIsRejected` |
| Interactions of other servers accepted (#10) | `OnlyConfiguredServerIsServed` |
| Token written to the log | `SecretsAreNotRevealed` |
| Start page made public; fallback policy removed | `EndpointAccessTests` and others |
| Cookie not persistent | `SignInLastsFourteenDays` |
| `MaximumAge` of four minutes | `DefaultsKeepTimeLimit` |

Integration tests: Docker is not available, so they did not run as they are.

- In the copy, with `PostgresFixture` pointed at a temporary local PostgreSQL 16 instead of the container (PostgreSQL 18), four passed: the ones in `HealthEndpointTests`, `DataProtectionTests` and `DatabaseMigrationTests` that do not start a container themselves. `WrongPasswordStopsApplication` first failed because that server accepted any password, and passed once it checked passwords.
- Not run at all: `ContainerImageTests` (its fixture and one test are changed), `DatabaseMigrationTests.StartWaitsForDatabase` and `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`. CI has to prove them.

Also tried: a callback while the client ID cannot be read leads to `/sign-in?failed=true`, which no test covers; the pages answer with `no-store`.

Not verified: a sign-in at the real Discord, including the confirmation page and the change of account.

## Follow-up candidates

_None_ beyond the logo that `06-implementer.md` names.
