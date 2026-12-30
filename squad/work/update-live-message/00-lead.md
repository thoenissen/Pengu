Role: lead
Commit: 4c14dbb84d3f1d23070e7d2ceb94240b2ef06dd8
Verdict: running

## Issues

- #11 "Keep the live message up to date until the stream ends". Depends on #10, which is closed (merged with #20). No comments. Concept sections 6.3 and 6.4.
- Neighbouring open issues that stay out of scope: #17 (close the live message when its notification is deleted), #18 (refresh channel names after a rename).

## Maintainer answers

The maintainer accepted the recommendation (option A) for all three open questions of `01-planner.md`:

1. Ended message: `Live since ...` becomes `Stream ended after 3 h 25 min`, or `Stream ended` when the end was missed; the preview image is removed, everything else stays.
2. Rejected change: the error is shown at the notification and the change is not repeated by itself; the next change or refresh brings the message up to date. A rejected closing is not repeated.
3. Text or mention changed during a stream: the running message takes the new values with the next edit, without notifying anybody.

The maintainer was also told, and did not object to: the message of a live stream is not edited while its notification is paused, also when the stream ends in the meantime; messages from before this change are edited once after the update.

Follow-up candidate: the maintainer wants the outdated note in `README.md` corrected briefly in this run.

## Decisions

| Decision | Reason | Source |
|---|---|---|
| Route both blocking findings and all notes of the plan review into revision 1 | The findings are internal and resolvable within the maintainer's answers; the notes are cheap to settle in the same revision | `03-plan-reviewer.md` |
| The last error stays after a later successful change of a message; the concept states it, and the pull request mentions it | It follows the existing rule that only a new announcement or a test message clears the error | `03-plan-reviewer.md`, note 4 |
| Notes 8 to 10 of the second plan review are settled during the implementation, without a plan revision: `docs/twitch.md` gets the sentence of note 8, the test of note 9 is added, and the reason of a temporary failure is logged once per series (note 10) | Small additions that do not change the approach | `05-plan-reviewer.md` |
| The implementer's deviations from the plan are accepted | Internal and small; the reason returned by `UpdateAsync` is what note 10 asks for | `06-implementer.md` |

## Follow-up candidates

- `README.md` line 6 still says nothing is announced yet, outdated since #20 (`01-planner.md`): `pull request`, the maintainer wants it corrected in this run.

## Next step

The implementer corrects the note in `README.md` and the wording named in `07-reviewer.md`, and writes `08-implementer.md`; a fresh reviewer checks it in `09-reviewer.md`. Then publish.
