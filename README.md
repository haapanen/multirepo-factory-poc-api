# multirepo-factory-poc-api

Todo CRUD API: ASP.NET Core minimal API, EF Core and Postgres. Normally started by
[multirepo-factory-poc-orchestrator](https://github.com/haapanen/multirepo-factory-poc-orchestrator).

| Endpoint | |
|---|---|
| `GET /api/todos?archived=false` | List active or archived todos |
| `GET /api/todos/{id}` | Get one |
| `POST /api/todos` | Create: `{ "text": "...", "dueDate": "2026-12-31" }`. `dueDate` is optional: a `YYYY-MM-DD` date or null; anything else is a 400. |
| `PUT /api/todos/{id}` | Update: `{ "text": "...", "completed": true }`. Setting `completed` to false also unarchives. Never changes `dueDate` or `pinned`. |
| `POST /api/todos/{id}/archive` | Archive a completed todo; 409 if it is still open or pinned |
| `POST /api/todos/{id}/pin` | Pin a todo, so that it is never archived. Also unarchives. No body; can be repeated. |
| `POST /api/todos/{id}/unpin` | Unpin a todo. No body; can be repeated. |
| `DELETE /api/todos/{id}` | Delete |

`text` is trimmed and must then be 1 to 200 characters; anything else is a 400.

`title` is the deprecated name of `text`. It is still accepted and returned until all callers have moved:

- Every returned todo has both, always with the same value.
- In a request, `title` is used only when `text` is missing or null. An empty or blank `text` is a 400.
- The 400 has both `text` and `title` in `errors`, whichever was sent.

Every returned todo has a `dueDate`: a `YYYY-MM-DD` string, or null when there is none.
It also has `pinned`: true or false, never null. New todos are not pinned.

Migrations are applied at startup. To add one after changing the model:

```bash
dotnet tool restore
ConnectionStrings__todos="Host=unused" dotnet ef migrations add <Name> --project src/TodoApi
```

Run the tests with `./check`. It needs Docker, for a throwaway Postgres.
