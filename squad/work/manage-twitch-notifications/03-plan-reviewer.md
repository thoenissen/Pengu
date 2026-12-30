Role: plan-reviewer
Commit: 2c955407e1a0af6bd4108e73a548e41ce7c048cb
Verdict: revise

## Findings
| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 1 | blocking | Tests | No test proves that editing stores changed values. "Edit" is in the scope of #9. An `UpdateAsync` that saves nothing, or drops one field, passes every named test. It is also not stated that the validation is proved for the edit page | `EditorKeepsStoredValues` posts the editor unchanged. `TwitchNotificationServiceTests` only asserts that updating *keeps* `IsPaused` and `LastError`. `InvalidInputIsRejected` and `OnlyOfferedValuesAreAccepted` do not say which page they post to, and `UpdateAsync` is a second path beside `AddAsync` | Name a page test that changes the Discord channel, the mention (role to none as well, so `MentionRoleId` is cleared) and the text and reads them back, and that an invalid edit shows its message and changes nothing |
| 2 | blocking | Decisions; Concept 6.2; Tests | The plan makes the repetition after five minutes a rule of the concept (`RequestReconciliation(isRepeated: true)` for add, pause, resume and delete), but no named test fails when the argument is left out | The parameter defaults to `false` (`TwitchSignals.cs`). `ChangesReachTwitch` asserts only subscriptions, which the first run already creates and deletes. `TwitchApplication` sets `FollowUpDelay` to one hour. The existing `RevocationRequiresRepetition` covers only the caller in `EventSubService` | Name a test for it, for example in `TwitchNotificationServiceTests` through `TwitchSignals.TryTakeReconciliationRequest(out isRepeated)` for each of the four changes, and that editing requests nothing |
| 3 | note | Concept and documentation | `docs/discord.md` stays unchanged and says "No bot permissions are required at the moment", while the Twitch page starts to warn about *View Channel*, *Send Messages* and *Mention Everyone*. An administrator who follows the guide sees a warning that the guide contradicts until #10 | `docs/discord.md`, sections *Invite the bot* and *Required intents and permissions*; #10 has the invitation and permissions in its scope | Leaving the invitation to #10 is fine. One sentence in the new section of `docs/twitch.md` on the warning and where to grant the permission would close the gap |
| 4 | note | Out of scope | "Closing the message, also after a pause or deletion during a stream: #11" does not hold for a deletion: the cascade removes the record with the message ID, so #11 has nothing left to close. Adding the channel again within 15 minutes of the start would also announce the same stream again in #10 | `PenguDbContext` (cascade), `TwitchStream.DiscordMessageId`; #11 has no criterion for it; concept 6.4 "announced at most once" | No change of this plan is needed, because nothing is sent yet. Record it as a follow-up instead of assigning it to #11 |

## Previous findings
_N/A._

## Maintainer questions
_None._

## Checked
- **Coverage**: compared all five acceptance criteria and the five scope items of #9 (no comments) with the plan. Each criterion has a named test that fails without the change; the scope item "edit" does not (#1). Test message and last error are in the scope of #10.
- **Premise**: #7 and #8 are closed. Read `TwitchReconciler`, `TwitchSignals`, `TwitchEventService`, `TwitchApiClient`, `TwitchTokenProvider`, `TwitchSettingsService`, `PenguDbContext`, the migration, the pages and the test infrastructure. Creation and deletion of subscriptions, the trigger, the dropped events, the unique index, the cascade and the unlimited text columns exist as described. A 400 of the token endpoint becomes `TwitchCredentialsRejectedException`, so mapping 400 of `GET users` to "unknown" does not hide rejected credentials. An unreachable database without a retry strategy is recognized by `DatabaseFailures.FindTransient`, by reading.
- **Premise, libraries**: decompiled Discord.Net 3.20.2 and ASP.NET Core 11.0.1. Confirmed: `Permissions.ResolveChannel` clears everything without *View Channel* and *Mention Everyone* without *Send Messages*; `GetChannelType` separates text and news from threads, voice and stage; `CurrentUser` is `null` without the member; `StaticHtmlRenderer` compares only a captured option value with the value of the select. Not repeated: the planner's gateway measurements (order of `READY` and `GUILD_CREATE`, cache after a disconnect) and form measurements.
- **Test infrastructure**: the gateway stub sends no server, `TwitchServerStub` has no `/helix/users`, `TwitchApplication` never sets `RunsBot`, `PageWidthTests` requests raw route patterns, and `GetPath` inserts `value.txt`, which an `:int` route does not match. The planned changes are needed.
- **Concept**: compared sections 3 to 8. The additions to 6.1 and 6.2 are listed; the three maintainer answers in `00-lead.md` are adopted as given.
- **Conventions**: feature folders, code-behind, static rendering, no new intent, setting or migration, server-side check of posted IDs, no public page. No violation found.
- **Tests**: read each named test against its criterion; see #1 and #2. Database behavior is covered by integration tests. Nothing was built or run for this review.
- **Simplicity**: reuses the reconciliation, the settings form pattern, `DatabaseFailures` and the existing table. No smaller design found that meets the criteria.
- **Open questions**: the remaining user-visible choices follow from #9, the concept or the maintainer's answers.
- The prompt carried no intended solution, suspected cause or hoped-for verdict.

## Follow-up candidates
- **Deleting a notification during a stream loses its message.** Deleting cascades to `TwitchStreams`, which holds the Discord channel and message ID. Once #10 sends messages, the message of a deleted notification stays "live" forever, and adding the channel again within 15 minutes of the start announces the same stream twice. #10 or #11 needs a rule for it.
- The planner's candidate (login and display name are never refreshed) is confirmed: no code in `src/Pengu` updates them.
