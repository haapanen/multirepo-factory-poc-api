# multirepo-factory-poc-api

Todo CRUD API: ASP.NET Core minimal API, EF Core and Postgres. Normally started by
[multirepo-factory-poc-orchestrator](https://github.com/haapanen/multirepo-factory-poc-orchestrator).

| Endpoint | |
|---|---|
| `GET /api/todos?archived=false` | List active or archived todos |
| `GET /api/todos/{id}` | Get one |
| `POST /api/todos` | Create: `{ "title": "...", "dueDate": "2026-12-31" }`. `dueDate` is optional: a `YYYY-MM-DD` date or null; anything else is a 400. |
| `PUT /api/todos/{id}` | Update: `{ "title": "...", "completed": true }`. Setting `completed` to false also unarchives. Never changes `dueDate`. |
| `POST /api/todos/{id}/archive` | Archive a completed todo; 409 if it is still open |
| `DELETE /api/todos/{id}` | Delete |

Every returned todo has a `dueDate`: a `YYYY-MM-DD` string, or null when there is none.

Migrations are applied at startup. To add one after changing the model:

```bash
dotnet tool restore
ConnectionStrings__todos="Host=unused" dotnet ef migrations add <Name> --project src/TodoApi
```

Run the tests with `./check`. It needs Docker, for a throwaway Postgres.
