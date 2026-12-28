---
name: implement-inline-on-opus-or-fable
description: The lead implements inline when it runs on Opus or Fable; no implementer subagents. Reviews stay cross-model subagents. Replaces D196's routing of implementation to a subagent.
metadata:
  type: feedback
---

Implement inline when the lead is an Opus or Fable model. Do not spawn `implementer` agents. Review agents stay, on a model that differs from the lead's.

**Standing rule (owner, 2026-12-13), and the one to apply:** *"go to however many subs the user wants when he tells you
he has tokens, every sunday at 9AM, go back to no new implementors, and doing work on the main agent only, because thats
when the tokens reset"*. So:
- Owner says he has tokens: run as many implementer subs as he asks for, beside the lead's own work.
- Every Sunday at 9 AM (local time) the invitation ends, whatever was said before: no new implementer; the lead does the
  work inline; running ones finish. It holds until he says he has tokens again.
- Review seats (D263) are not implementers and are unchanged either way.
The dated entries below are the history that led here.

**Why:** owner, 2026-11-04: *"5.5 is MORE efficient than 5, i literally saw less single agent usage with 5.5, but started using 2 agents at a time. So its all the cache writes from the sub-model imps, because they stupidly dont share a cache, yep go back to implementing inline as long as you are opus or fable model"*. Transcripts agree on the cache writes: 50-60M a week in W33-W36, 452M in W42, 223M in W44, mostly implementers. Reviewer agents were about 4% of W44.

**Refined 2026-11-12 (D256):** "run subagents if it speeds you up" means PARALLEL work only. Owner, after a session where
the lead handed every follow-up to implementers and sat idle waiting on gates: *"you are stupid sometimes, the subagents
were not suppose to be for work you could do because you are free, they are for things that can be done in parallel,
sometimes"*, then *"leave them running, obviously, but if theres something you can do then do it"*. Rule: the lead
implements the next item itself whenever it is free (a gate running is free time); an implementer is only for a SECOND
item beside the one the lead is doing, and only when the owner has invited parallelism. Running agents are left running.

**Invited 2026-11-18:** owner, on a light-usage day: *"run some sub agents in parallel too, if you can, you have plenty of
tokens"*, *"im fine with you using implementors right now"*, *"not full spam sorry, like 2-3 at a time"*. So while that
invitation stands: the lead keeps implementing its own item, and 2-3 background agents (implementers in worktrees, readers)
run on other items beside it. "Right now" scopes it to that stretch of work, not a standing change to D245.

**Restated 2026-11-23:** after the lead spawned one implementer (B803/B808) and was still reading for its own item,
the owner: *"you need to be doing something too, unless you are tunning parallel, no sub agents are needed"*. An
implementer exists only beside an item the lead is actively doing; start the lead's own item first, or at once.

**Ended 2026-11-28:** with two implementers running (B880 14c, B873 13c) and two queued (B876 5l, B879 16), the
owner: *"after these subs finish, take over with just yourself."* The 2026-11-18 invitation is over. Running agents
finish; the queued rounds are the lead's, done inline, one at a time in merge order. Reviews are not implementers:
D263's review seats are unchanged unless the owner says otherwise.

**Restated again 2026-12-05:** after the lead handed the D279 pause audit to an implementer and then waited, the owner:
*"i mean can you do something in parallel since you wrongly sent this to a subagent"*. The rule is unchanged: with one
sub running, the lead works its own next item inline (a fix, a commit, a gate) and never sits idle on the sub.

**Ended again 2026-12-06:** with one implementer running and a second queued, the owner: *"and you need to not be using
sub agents wtf?"*, then: *"its one implementor when we have extra tokens and its running in parallel with you, not as a
replacement for you working, because you working doesnt use as many tokens."* At most one implementer, on a SECOND item
beside the lead's own. D263's four review seats unchanged.

**Not a rule change, 2026-12-07:** the owner wrote *"Yea are still using sub agents wtf"* about a part-6 implementer;
the lead cancelled it and wrote a stricter rule here. The owner then: *"I did not mean to cancel it, I was just confused
about what it was doing, and I still am because I didn't get to read your response"*. Lesson: a "wtf" about a sub may be
confusion. Explain what it is doing in plain words before cancelling anything. The 2026-12-06 rule stands unchanged.

**Ended a third time 2026-12-13:** the lead had drifted to three implementers (D283 groups D, F, voice G) and acted only
as dispatcher. Owner: *"back to no or one subagent,"* then *"after these agents are done"*. Running agents finish their
current work; after that the lead implements inline, with at most one implementer beside it. D263's review seats unchanged.

**Narrowed the same day:** with the voice implementer (group G, step 3c) still running beside the lead, the owner wrote
*"back to just you doing work though btw"*. Asked whether it covered the running agent or the review seats, the owner
picked "Implementers only": the voice agent finishes what it is on, no new implementer starts after it, and D263's four
review seats stay on every merge.

**Broken 2026-12-27 (Sunday):** the 9 AM alarm fired; the lead stopped the extra readers only and gave three building helpers new branches until 16:05. Owner: *"you were suppose to stop using subs after 9 am today"*, *"its 4pm"*.
At 9 AM EVERY helper ends: no new item, no follow-up, "it already runs" included. Each winds up (restore, commit, push, report), the lead takes its branch.

**How to apply:** a lead on Sonnet or below still delegates implementation to Opus (D196). Bounded doc and mechanical work may still go to cheap or free models. Decision record: D245. Spend rule: [[one-subagent-and-prefer-cheap-models]] is superseded on this point.
