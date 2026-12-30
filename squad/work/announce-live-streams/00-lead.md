Role: lead
Commit: 27dcb2ee9b0ec787abe21ca376f4896612883356
Verdict: running

## Issues

- #10 Announce live streams with a Components V2 message. Depends on #8 and #9 (both closed). No comments, so no clarifications from the maintainer.

## Maintainer answers

Questions as numbered in `01-planner.md`:

1. How late an announcement may be sent for a start that came from an event: option B, as long as the stream is live. The 15 minutes stay limited to streams found by the reconciliation or by adding a channel.
2. Unknown whether Discord created the message: option A, do not send again and show an error.
3. Test message while the notification is paused: option A, allowed.
4. Texts and content of the test message, placeholders and errors: accepted as proposed.
5. Announcement rejected by Discord for a missing permission or a missing Discord channel (question in `03-plan-reviewer.md`): option A. An error that does not resolve itself is final; nothing more is sent until the next stream. Repeating the request every minute has no benefit.
6. Error when the bot is not on the server anymore (question in `05-plan-reviewer.md`): option A, the new text `The bot is not a member of the server.` Answer 5 applies to this case as well.

## Decisions

| Decision | Reason | Source |
|---|---|---|
| Finding 10: remove the exception instead of documenting it; a start that arrived as an event stays announceable while the stream is live, also when the event was given up | Follows maintainer answer 1 | `05-plan-reviewer.md` |
| The one-day retention of given-up events stays; the remaining case (stream live for more than a day while Twitch or the application was unavailable that long) is stated in concept 6.4 and in the pull request's review notes | Extremely rare; no reason to change the retention | `06-planner.md` |
| Notes 13 and 14 of the approved plan's review are part of the implementation; note 15 is accepted knowingly | 13 protects criterion 3, 14 keeps the documentation complete; 15 is rare and costs a request in every normal case to avoid | `07-plan-reviewer.md` |
| Repair round 1 takes finding 16 and the notes 17, 18 and 19 | A round is needed anyway, and the notes are small | `09-reviewer.md` |

## Follow-up candidates

None yet.

## Next step

Repair round 1 of 3: a fresh implementer writes `10-implementer.md`; then a fresh reviewer writes `11-reviewer.md`.
