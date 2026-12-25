using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace TodoApi.Tests;

// Tests share one database, so each works only with todos it created.
public class TodoEndpointsTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private readonly HttpClient _api = fixture.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_is_ok() => Assert.Equal("ok", await _api.GetStringAsync("/health", Ct));

    // Other repositories read these fields. Adding one is fine; renaming or removing one breaks them.
    [Fact]
    public async Task Todo_keeps_the_fields_other_services_use()
    {
        var response = await _api.PostAsJsonAsync("/api/todos", new { title = "contract" }, Ct);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(JsonValueKind.Number, json.GetProperty("id").ValueKind);
        Assert.Equal("contract", json.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.String, json.GetProperty("createdAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("completedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("archivedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("dueDate").ValueKind);
    }

    [Fact]
    public async Task Due_date_is_returned_as_it_was_sent()
    {
        const string dueDate = "2020-02-29"; // Past dates are allowed.
        var response = await _api.PostAsJsonAsync("/api/todos", new { title = "due", dueDate }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = created.GetProperty("id").GetInt32();

        var got = await _api.GetFromJsonAsync<JsonElement>($"/api/todos/{id}", Ct);
        var list = await _api.GetFromJsonAsync<JsonElement>("/api/todos", Ct);
        var listed = list.EnumerateArray().Single(t => t.GetProperty("id").GetInt32() == id);

        Assert.Equal(dueDate, created.GetProperty("dueDate").GetString());
        Assert.Equal(dueDate, got.GetProperty("dueDate").GetString());
        Assert.Equal(dueDate, listed.GetProperty("dueDate").GetString());
    }

    [Fact]
    public async Task Due_date_can_be_null()
    {
        var response = await _api.PostAsJsonAsync("/api/todos", new { title = "no due date", dueDate = (string?)null }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(JsonValueKind.Null, json.GetProperty("dueDate").ValueKind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-02-30")]
    [InlineData("2026-02-03T00:00:00")]
    [InlineData("2026-02-03T00:00:00Z")]
    public async Task An_invalid_due_date_is_rejected_and_creates_nothing(string dueDate)
    {
        var title = $"invalid {Guid.NewGuid()}";
        var response = await _api.PostAsJsonAsync("/api/todos", new { title, dueDate }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(await List(archived: false), t => t.Title == title);
    }

    [Fact]
    public async Task Completing_archiving_and_reopening_keep_the_due_date()
    {
        var dueDate = new DateOnly(2026, 2, 3);
        var todo = await Read(await _api.PostAsJsonAsync("/api/todos", new { title = "due", dueDate }, Ct));

        Assert.Equal(dueDate, (await Update(todo, completed: true)).DueDate);
        Assert.Equal(HttpStatusCode.NoContent, await Archive(todo.Id));
        Assert.Equal(dueDate, (await Get(todo.Id)).DueDate);
        Assert.Equal(dueDate, (await Update(todo, completed: false)).DueDate);
        Assert.Equal(dueDate, (await Get(todo.Id)).DueDate);
    }

    [Fact]
    public async Task Create_trims_the_title_and_lists_the_todo_as_active()
    {
        var response = await _api.PostAsJsonAsync("/api/todos", new { title = "  buy milk  " }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var todo = (await response.Content.ReadFromJsonAsync<Todo>(Ct))!;

        Assert.Equal("buy milk", todo.Title);
        Assert.Equal($"/api/todos/{todo.Id}", response.Headers.Location?.ToString());
        Assert.Contains(await List(archived: false), t => t.Id == todo.Id);
        Assert.DoesNotContain(await List(archived: true), t => t.Id == todo.Id);
    }

    [Fact]
    public async Task Title_must_be_between_1_and_200_characters()
    {
        var todo = await Create();
        foreach (var title in new[] { null, "", "   ", new string('x', 201) })
        {
            var create = await _api.PostAsJsonAsync("/api/todos", new { title }, Ct);
            var update = await _api.PutAsJsonAsync($"/api/todos/{todo.Id}", new { title, completed = false }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        }
        Assert.Equal(200, (await Create(new string('x', 200))).Title.Length);
    }

    [Fact]
    public async Task Completing_again_keeps_the_first_completion_time()
    {
        var todo = await Create();
        var first = await Update(todo, completed: true);
        var second = await Update(first, completed: true);

        Assert.NotNull(first.CompletedAt);
        // Postgres stores microseconds, so the first response is slightly more precise.
        Assert.Equal(first.CompletedAt.Value, second.CompletedAt!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task An_open_todo_cannot_be_archived()
    {
        var todo = await Create();

        Assert.Equal(HttpStatusCode.Conflict, await Archive(todo.Id));
        Assert.Null((await Get(todo.Id)).ArchivedAt);
    }

    [Fact]
    public async Task Archiving_moves_a_completed_todo_and_reopening_brings_it_back()
    {
        var todo = await Update(await Create(), completed: true);

        Assert.Equal(HttpStatusCode.NoContent, await Archive(todo.Id));
        Assert.Contains(await List(archived: true), t => t.Id == todo.Id);
        Assert.DoesNotContain(await List(archived: false), t => t.Id == todo.Id);

        var reopened = await Update(todo, completed: false);
        Assert.Null(reopened.CompletedAt);
        Assert.Null(reopened.ArchivedAt);
        Assert.Contains(await List(archived: false), t => t.Id == todo.Id);
    }

    [Fact]
    public async Task Delete_removes_the_todo()
    {
        var todo = await Create();

        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/todos/{todo.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.GetAsync($"/api/todos/{todo.Id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Unknown_ids_return_404()
    {
        const string url = "/api/todos/2147483647";
        Assert.Equal(HttpStatusCode.NotFound, (await _api.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.DeleteAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await Archive(int.MaxValue));
        var update = await _api.PutAsJsonAsync(url, new { title = "x", completed = false }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
    }

    private async Task<Todo> Create(string title = "test") =>
        await Read(await _api.PostAsJsonAsync("/api/todos", new { title }, Ct));

    private async Task<Todo> Update(Todo todo, bool completed) =>
        await Read(await _api.PutAsJsonAsync($"/api/todos/{todo.Id}", new { title = todo.Title, completed }, Ct));

    private async Task<HttpStatusCode> Archive(int id) =>
        (await _api.PostAsync($"/api/todos/{id}/archive", null, Ct)).StatusCode;

    private async Task<Todo> Get(int id) => (await _api.GetFromJsonAsync<Todo>($"/api/todos/{id}", Ct))!;

    private async Task<Todo[]> List(bool archived) =>
        (await _api.GetFromJsonAsync<Todo[]>($"/api/todos?archived={(archived ? "true" : "false")}", Ct))!;

    private static async Task<Todo> Read(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Todo>(Ct))!;
    }
}
