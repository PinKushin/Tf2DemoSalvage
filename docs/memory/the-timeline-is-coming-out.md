---
name: the-timeline-is-coming-out
description: DemoTimeline is being replaced by the host (D283); its gaps are not fixed in place and reviews must not chase them.
metadata:
  node_type: memory
  type: feedback
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-15T03:29:07.219Z
---

`DemoTimeline` is the old per-tick summary that D283 replaces with the host (TF2's client, entity by entity). A gap
that exists only in the timeline's own path (e.g. B944, the paused and not-yet-landed player frames) is not fixed in
the timeline: it closes when D283 moves that reader to the host. Do not build parity into the timeline.

**Why:** owner, 2026-12-14, after B936 grew timeline items from review findings: *"the timeline shoiuld be coming out
for the most part isnt it? ... like we were redoing it, thats what we have been building towards, because we fucked it
up earlier"* and *"You are getting in the weeds on the old timeline i think, the reviews may have caused that so make sure
they know whats going on"*. D289 records it.

**How to apply:** every review brief carries one line: "DemoTimeline is being replaced by the host (D283); a gap only in
the timeline's own path is not a finding for this branch, name it in one line at most". Implementer briefs too. A
timeline-only gap found: one line in the risk entry pointing at the D283 step that removes it, no code.

**Second correction, 2026-12-18 (D289 addendum):** *"thats all we are supoposd to be doing right now, is getting this
refactor done and the old timeline BS out"*, then, correcting a reading that parked host bugs: *"if these bugs are in
the new code, and not the old, they do have to be fixed for the refactor"* and *"if the bug was also in the old
timeline so a new release with the new refactor wont be worse than the current release, its fine to file"*. Test (D285):
would the release be worse. Host bug the timeline lacked: fix before merge. Host bug the timeline shares: file. Old
timeline only, or only from running both: no work, goes with the timeline. Related:
[[a-filed-part-is-not-split-off-to-merge]], [[ask-the-owner-in-plain-words]].
