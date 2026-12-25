using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace TodoApi;

public record CreatePerson(string? Name);

public static class PersonEndpoints
{
    public const int MaxNameLength = 100;

    public static void MapPeople(this IEndpointRouteBuilder app)
    {
        var people = app.MapGroup("/api/people");

        people.MapGet("/", async (TodoDb db) => await db.People.AsNoTracking().OrderBy(p => p.Id).ToListAsync());

        people.MapPost("/", async Task<Results<Created<Person>, ValidationProblem>> (CreatePerson input, TodoDb db) =>
        {
            var name = input.Name?.Trim() ?? "";
            if (name.Length is 0 or > MaxNameLength)
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["name"] = [$"Name must be between 1 and {MaxNameLength} characters."],
                });

            var person = new Person { Name = name };
            db.People.Add(person);
            await db.SaveChangesAsync();
            // There is no endpoint for a single person, so this points at the list.
            return TypedResults.Created("/api/people", person);
        });

        // The foreign key unassigns the person's todos.
        people.MapDelete("/{id:int}", async Task<Results<NoContent, NotFound>> (int id, TodoDb db) =>
            await db.People.Where(p => p.Id == id).ExecuteDeleteAsync() > 0
                ? TypedResults.NoContent()
                : TypedResults.NotFound());
    }
}
