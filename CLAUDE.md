# Todo API

One service of a system spread over several repositories. The orchestrator repository runs them together
and holds the end-to-end tests.

Run `./check` before calling a change done. CI runs the same script, and it must pass to merge. Do not weaken
or remove a test to make it pass; if a test is wrong, say so and explain why.

- `src/TodoApi/TodoEndpoints.cs` and `PersonEndpoints.cs` hold the endpoints, `Todo.cs` and `Person.cs` the
  model. `Todo.cs` also has the `DbContext`.
- `tests/TodoApi.Tests` runs the real API against a throwaway Postgres container, so Docker must be running.
- After changing the model, add a migration (see README.md). Migrations run at startup. Never edit one that is
  already on main.

## Contract

The frontend and the background service call this API from their own repositories and are released separately.
Every change must work with the versions of them on main: add fields and endpoints freely, but never rename,
remove or tighten one in the same change that introduces its replacement.
