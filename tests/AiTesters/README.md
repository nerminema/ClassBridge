# AI testers

Simulated users who go through ClassBridge in a real browser and report what happened to them.
They are not real users: use them to find broken or confusing steps, not to measure how people feel.

## Setup

1. Restore a **throwaway** database. Never point testers at `ClassBridgeDb`.
2. Start the app on `http://127.0.0.1:5298` with that database, `EmailSettings__Enabled=false`,
   a blank `OpenRouter__ApiKey` and the bootstrap accounts disabled.
3. Run the testers one after another, in the order below. Each one gets `_rules.md`, its own brief,
   and the test accounts' email and password (kept out of this repository).
4. Stop the app and drop the database.

## Order

| Round | Brief | Why in this order |
|---|---|---|
| 1 | `teacher.md` | Creates the homework and quiz the others meet |
| 2 | `student.md` | Does that work |
| 3 | `teacher-return.md` | Marks it |
| 4 | `parent.md` | Reads the result |

Reports go to `reports/` as `<role>.md`, plus `summary.md`.
