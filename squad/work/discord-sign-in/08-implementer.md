Role: implementer
Commit: f08450e25b0801c2af255f7d8c09fd5899503ff8
Verdict: done

One issue: #6. Repair round 1, note #12 of `07-reviewer.md` as decided in `00-lead.md`. The prompt carried no intended solution beyond that decision; the maintainer's two chat answers came along as background.

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Infrastructure/Access/AccessOptions.cs` | New `FailureDuration`, 5 s | 2 |
| `src/Pengu/Infrastructure/Access/AdministratorService.cs`, `AdministratorCheck.cs` | After a failure, Discord is not asked again for this user until `FailureDuration` has passed. Every call in between decides anew from the last result and `MaximumAge`. The remarks describe this | 2 |
| `src/Pengu/Infrastructure/Access/ClientIdService.cs` (new), `AccessServiceCollectionExtensions.cs` | Reads the client ID with one shared request, limited by `RequestTimeout`, and reuses a failure for `FailureDuration` | 1 |
| `src/Pengu/Infrastructure/Access/DiscordAuthenticationHandler.cs` | Uses `ClientIdService` in the challenge and the callback; both still lead to `/sign-in?failed=true` | 1 |
| `docs/architecture.md` | Reuse of failures, client ID | 2 |

The five-minute bound is unchanged: a reused failure never extends `MaximumAge`, so the upper bounds stay 2 min 20 s and 4 min 20 s.

## Deviations from the plan

- A new request after every failure is replaced, as decided by the lead.
- Requests for the client ID are shared as well, which the decision does not name. Without it, simultaneous requests all reach Discord before the first failure is known.
- The warning about an unreadable client ID is now logged once per request to Discord instead of once per visitor, by `ClientIdService`. In the callback, the general warning of a failed sign-in follows for each visitor as before.

## Tests

With only the new option in place, these failed before the fix:

| Test | Before the fix |
|---|---|
| `AdministratorServiceTests.FailureIsReusedForLimitedTime` (401, 403, 502) | 20 requests instead of 1 |
| `AdministratorServiceTests.ReusedFailureDoesNotExtendResult` | 3 requests instead of 2 |
| `SignInTests.FailedClientIdIsReusedForLimitedTime` (challenge and callback, simultaneous and consecutive, then a successful sign-in) | 40 requests instead of 1 |

- Changed: `AdministratorServiceTests.UnansweredRequestEndsWithinLimit` moves the clock by `FailureDuration` before it expects a new request, because the decision replaces the immediate one. Its other assertions are unchanged.
- Tried and reverted; each made at least one of the new tests fail: reusing a failure without looking at `MaximumAge`, never asking again for the client ID, not sharing its request.

## Checks run

- `dotnet tool run reihitsu-format --check`: 0 of 74 files need formatting.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --filter "Category!=Integration"`: 89 passed, 0 failed, three times in a row.
- Not run: the integration tests, because Docker is not available.

## Repairs

- #12 fixed, as described above. The limit applies per user for the permission check and to the whole application for the client ID. Many different signed-in users can still each cause one request per five seconds while Discord fails.

## Follow-up candidates

_None_ beyond the logo already listed.
