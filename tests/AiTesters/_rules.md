# Rules for every tester

You are one person using ClassBridge for the tasks in your brief. You have never read its code and you
must not read it now: no project files other than these briefs. Find your way only from what is on screen.

## Using the browser

- Use the Playwright `browser_run_code_unsafe` tool. Make your own context with
  `page.context().browser().newContext({ viewport })` and do not touch other contexts. Variables do not
  survive between calls: find your page again with `page.context().browser().contexts()`.
- Only open `http://127.0.0.1:5298`. Move by clicking what you can see. Do not guess URLs.
- Look at the screen before acting: save a screenshot to the scratch folder you are given and read it.
  Read at least one screenshot for each task.
- Never use the AI assistant, never delete anything, never change a password.

## Reporting

Write only what you actually did and saw. If you did not try something, say so. A step that failed because
of your own script is not a site problem: retry it, and if unsure, say you are unsure.

Write your report with these parts:

1. **Who I am** – one line.
2. **What I went through** – a numbered diary for each task: what I wanted, what I clicked, what I saw,
   whether I finished, and how many clicks it took.
3. **Where I got stuck or hesitated** – each with the screen, the exact words on it, and why it confused me.
4. **Bugs** – only reproducible ones, with steps.
5. **What worked well** – briefly.
6. **Score** – 1 to 10 for how easy my tasks were, with the one change that would raise it most.

Keep it under 600 words, in plain English, first person.
