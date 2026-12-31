---
name: plan-a-piece
description: Use before anyone builds a House Style piece that has no plan, and when a third look still finds something serious. Says what a plan has to settle and when it's ready.
---
# Plan a piece
Read `process/playbook.md` first, then the 18 lines of the plan checklist. Every line that applies gets an answer a stranger could test.

1. **Run today's code to find out.** Mark each claim: ran, read, proven in Flare, or not confirmed.
2. **Ask Flare first.** A fact about Flare that nobody proved goes under `Unproven`. It's tried in real Flare as a live test that
   stays, and the answer goes in `docs/flare-api-notes.md`. Nothing is built on it before that.
3. **If it changes a writer's files,** a new agent gets the plan and tries to lose text on today's engine. It hands back what it found, each with
   the input. You correct the plan, and it tries again until nothing is left.
4. **If it uses AI,** write down the bar it has to meet on real topics (`measure-quality`), and what ships without the trial: nothing, or the
   way that needs no AI. The trial waits until Arthur allows paid AI. The piece doesn't: it's built on made-up answers, with that part switched off.
5. **Fill in the form** under the piece's heading, and run `python3 process/hs.py plan <file> <piece>`.

```
Ready: yes | no, <what's open>
Writes: open topic | closed files | outside files | shared folder | settings | nothing
Unproven: nothing | <the question for Flare>
Hostile reader: found 4, 0 left | found 0, 0 left, tried <what> | not needed
Cases: <where the list of cases is>
Most likely fault: <what a writer would see, and how they get their work back>
Guard: <shared parts only: what a later change can no longer do, and what the message says to use> | none, <why>
```
A guard is a row in the one test that lists each old way, where it's still allowed and what to use instead. It lands with the shared part.
Anything that remembers more than one step (a history, a queue, undo) gets one long seeded session in its cases: every action in mixed
order, a crash and a restart included, checked after each step, as `ReviewFastCheck` does.
Pieces that are built together have one heading in the plan and one branch on the list. Any other piece gets a heading of its own, that starts
with its number. A part of a piece gets one below the whole piece's.
For a question that only Flare can answer, `Cases` names its runs on page 90 of the plans and their control, and `Writes` is “nothing”.
Report every file the piece will change or add, for the list. Say what the list has wrong about it: its kind, its title, or what it waits for.
If a line of the checklist can't be answered, change the design and not the checklist. Leaving the piece out is Arthur's call.
