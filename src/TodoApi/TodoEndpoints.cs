using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TodoApi;

// Title is deprecated: it is used only when Text is missing or null, until all callers send Text.
public record CreateTodo(string? Text, string? Title, DateOnly? DueDate);

public record UpdateTodo(string? Text, string? Title, bool Completed);

public record AssignTodo(int? PersonId);

public static class TodoEndpoints
{
    public const int MaxTitleLength = 200;

    public static void MapTodos(this IEndpointRouteBuilder app)
    {
        var todos = app.MapGroup("/api/todos");

        todos.MapGet("/", async (TodoDb db, bool archived = false) =>
            await db.Todos.AsNoTracking()
                .Where(t => (t.ArchivedAt != null) == archived)
                .OrderBy(t => t.Id)
                .ToListAsync());

        todos.MapGet("/{id:int}", async Task<Results<Ok<Todo>, NotFound>> (int id, TodoDb db) =>
            await db.Todos.FindAsync(id) is { } todo ? TypedResults.Ok(todo) : TypedResults.NotFound());

        todos.MapPost("/", async Task<Results<Created<Todo>, ValidationProblem>> (CreateTodo input, TodoDb db) =>
        {
            if (!TryGetText(input.Text ?? input.Title, out var text, out var problem)) return problem;

            var todo = new Todo { Title = text, CreatedAt = DateTimeOffset.UtcNow, DueDate = input.DueDate };
            db.Todos.Add(todo);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/todos/{todo.Id}", todo);
        });

        todos.MapPut("/{id:int}", async Task<Results<Ok<Todo>, NotFound, ValidationProblem>> (int id, UpdateTodo input, TodoDb db) =>
        {
            if (!TryGetText(input.Text ?? input.Title, out var text, out var problem)) return problem;
            if (await db.Todos.FindAsync(id) is not { } todo) return TypedResults.NotFound();

            todo.Title = text;
            todo.CompletedAt = input.Completed ? todo.CompletedAt ?? DateTimeOffset.UtcNow : null;
            if (!input.Completed) todo.ArchivedAt = null;
            await db.SaveChangesAsync();
            return TypedResults.Ok(todo);
        });

        // Used by the background service. Archiving something still open is a conflict: the user may
        // have reopened the todo after the service listed it. So is archiving a pinned todo. The check and
        // the write are one update, so that a todo pinned at the same moment is never archived.
        todos.MapPost("/{id:int}/archive", async Task<Results<NoContent, NotFound, Conflict>> (int id, TodoDb db) =>
        {
            var now = DateTimeOffset.UtcNow;
            var archived = await db.Todos
                .Where(t => t.Id == id && t.CompletedAt != null && !t.Pinned)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ArchivedAt, t => t.ArchivedAt ?? now));
            if (archived > 0) return TypedResults.NoContent();

            return await db.Todos.AnyAsync(t => t.Id == id) ? TypedResults.Conflict() : TypedResults.NotFound();
        });

        // A pinned todo is never archived, so pinning an archived one brings it back to the active list.
        todos.MapPost("/{id:int}/pin", async Task<Results<NoContent, NotFound>> (int id, TodoDb db) =>
            await db.Todos.Where(t => t.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Pinned, true)
                .SetProperty(t => t.ArchivedAt, (DateTimeOffset?)null)) > 0
                ? TypedResults.NoContent()
                : TypedResults.NotFound());

        todos.MapPost("/{id:int}/unpin", async Task<Results<NoContent, NotFound>> (int id, TodoDb db) =>
            await db.Todos.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.Pinned, false)) > 0
                ? TypedResults.NoContent()
                : TypedResults.NotFound());

        // The foreign key checks the person, so that one deleted at the same moment is also a 400. An unknown
        // todo updates no row and so never reaches that check: it is a 404 whoever the person is.
        todos.MapPost("/{id:int}/assign", async Task<Results<NoContent, NotFound, ValidationProblem>> (int id, AssignTodo input, TodoDb db) =>
        {
            if (input.PersonId is not { } personId) return PersonProblem("A person is required.");
            try
            {
                return await db.Todos.Where(t => t.Id == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.AssigneeId, personId)) > 0
                    ? TypedResults.NoContent()
                    : TypedResults.NotFound();
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                return PersonProblem("There is no such person.");
            }
        });

        todos.MapPost("/{id:int}/unassign", async Task<Results<NoContent, NotFound>> (int id, TodoDb db) =>
            await db.Todos.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.AssigneeId, (int?)null)) > 0
                ? TypedResults.NoContent()
                : TypedResults.NotFound());

        // Deletes every todo, including pinned and archived ones.
        todos.MapDelete("/", async Task<NoContent> (TodoDb db) =>
        {
            await db.Todos.ExecuteDeleteAsync();
            return TypedResults.NoContent();
        });

        todos.MapDelete("/{id:int}", async Task<Results<NoContent, NotFound>> (int id, TodoDb db) =>
            await db.Todos.Where(t => t.Id == id).ExecuteDeleteAsync() > 0
                ? TypedResults.NoContent()
                : TypedResults.NotFound());
    }

    private static ValidationProblem PersonProblem(string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["personId"] = [message] });

    private static bool TryGetText(string? input, out string text, out ValidationProblem problem)
    {
        text = input?.Trim() ?? "";
        var ok = text.Length is > 0 and <= MaxTitleLength;
        problem = ok ? null! : TypedResults.ValidationProblem(new Dictionary<string, string[]>
        {
            ["text"] = [$"Text must be between 1 and {MaxTitleLength} characters."],
            ["title"] = [$"Title must be between 1 and {MaxTitleLength} characters."],
        });
        return ok;
    }
}
