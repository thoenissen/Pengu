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

## Decisions

| Decision | Reason | Source |
|---|---|---|

## Follow-up candidates

- `README.md` line 6 still says nothing is announced yet, outdated since #20 (`01-planner.md`): undecided.

## Next step

Planner folds the answers into `02-planner.md`, then a fresh plan reviewer writes `03-plan-reviewer.md`.
