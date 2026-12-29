Role: reviewer
Commit: bbff09036e1f51bf131d32b403bd02958cce216b
Verdict: pass

One issue: #6. The prompt carried no intended solution; the maintainer's chat answers came along as background and match `00-lead.md`.

## Scope

Repair delta of `bbff090` against `d0aeff6` (base `origin/main`, `4c20837`), with the callers it reaches. The checkout is the named SHA, and the diff is what `08-implementer.md` describes. The repair goes slightly beyond its finding: the new `ClientIdService` also shares simultaneous requests. This is listed as a deviation and justified, because simultaneous requests would otherwise all reach Discord before the first failure is known. The class was reviewed completely.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 13 | note | `src/Pengu/Infrastructure/Access/ClientIdService.cs` (class remarks); exchange of the code in `DiscordAuthenticationHandler` | "a visitor cannot make rejected requests to Discord add up" holds for the client ID only. An anonymous visitor can start a sign-in and call `/sign-in/callback` with the valid state and an invented code; each time one request goes to the token endpoint. Measured with a stub that answers 401: 200 attempts sent 200 requests. This matters only while `Discord__ClientSecret` is wrong, if Discord answers that with 401 (not tried at the real Discord): the bot still works then, and a block of the address would stop it. With a correct secret the stub's answer for an invented code is 400, which is not among the statuses that lead to the block. The path existed before the repair, and `07-reviewer.md` did not name it. It does not block: it needs a faulty configuration in which nobody can sign in | Limit the remark to the requests for the client ID, or accept it |

No blocking finding.

What the repair must keep, checked in the code:

- **Criterion 1:** a failure to read the client ID still leads to `/sign-in?failed=true` in the challenge and the callback, and a sign-in succeeds after `FailureDuration`.
- **Criterion 2:** a reused failure is decided anew against `MaximumAge` on every call, so the upper bounds stay 2 min 20 s and 4 min 20 s.
- **Criteria 3 to 5:** the repair changes no endpoint, policy or setting; the new warning holds only the message of the exception, as before. Their tests pass.

The changed assertion in `UnansweredRequestEndsWithinLimit` follows from the lead's decision and weakens nothing else. `docs/architecture.md` agrees with the code; `docs/concept.md` needs no change.

## Previous findings

- #12: closed. The same measurement with 401, 403 and 502: 200 requests to `/sign-in/discord` plus 200 to `/sign-in/callback` now send one request to Discord, and 200 page requests of a signed-in user without the permission send one. As `08-implementer.md` says, the limit for the permission applies per user.

## Checks run

- `dotnet tool run reihitsu-format --check`: `0 of 74 file(s) need formatting.`
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors; the same in a fresh copy without build output.
- `dotnet test -c Release --filter "Category!=Integration"`: 89 passed, 0 failed, 0 skipped.
- `dotnet ef migrations has-pending-model-changes`: no changes.

In a copy outside the working tree, which is deleted, each of these changes was made alone. The unchanged copy passed with 89 tests:

| Change | Failing tests |
|---|---|
| Failure of the permission check not reused | `FailureIsReusedForLimitedTime` (3 cases), `ReusedFailureDoesNotExtendResult` |
| Reused failure ignores `MaximumAge` | `ReusedFailureDoesNotExtendResult`, `FailureKeepsPositiveResultForLimitedTime` |
| Failed client ID never asked again; not reused; request not shared (three separate changes) | `FailedClientIdIsReusedForLimitedTime` each time |

Also tried there:

- A caller that leaves does not end the shared request; the next caller gets the client ID, with one request in total.
- An unanswered request for the client ID ends after `RequestTimeout`, and a sign-in starts after `FailureDuration`.
- 16 parallel callers for two seconds with the real clock and a `FailureDuration` of 200 ms sent 10 requests for the client ID and 10 for the permission.

Not run: the integration tests, because Docker is not available. The repair changes none of them; CI has to prove them, as `07-reviewer.md` lists. Not verified: a sign-in at the real Discord.

## Follow-up candidates

_None._
