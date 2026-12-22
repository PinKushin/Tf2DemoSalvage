---
name: the-valve-design-is-the-point
description: "In the D283 refactor, moving a piece of state to where Valve's client keeps it is the goal itself; never frame it as a cost, a risk or a reason to pause for review."
metadata:
  node_type: memory
  type: feedback
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-19T01:36:05.678Z
---

On 2026-12-18 the lead wrote up the items move to the host (D295) as a "design change" that needed a review before any
code, and called folding it into 3b+3c too large. The owner's reply: "the design change is the fucking point", then
"the point is to get the design to valve".

**Why:** the whole refactor (D283) exists to make the viewer's structure the engine's. Presenting a move toward
the engine's structure as something to weigh, review or defer is backwards. The only open questions are what the engine
does, and those are answered by reading the engine, not by holding a design review.

**How to apply:** when the engine read says where a piece of state lives, move it there and remove the old builder.
Read the engine first, then build. Do not stop to ask whether to match Valve, and do not offer a smaller step that keeps
the old shape longer. Code review still happens before a merge, but there is no design-review gate in front of moving to
Valve's shape. Related: [[valve-parity-is-the-first-principle]], [[one-builder-not-one-rule-two-callers]].

**Do not hand him order-of-work or structure questions.** Same day: *"I'm not understanding any of the decisions you have
been giving me either, they are not really my decisions, you have the rules and what is the problem, I shouldn't be
having to make minuscule decisions that I really am not sure of"*. The items-order question (D295) was one: the rules
(Valve's shape, D293 one builder, D283 the timeline goes) answered it. Ask him only what he can see, or what the engine
leaves ambiguous.
