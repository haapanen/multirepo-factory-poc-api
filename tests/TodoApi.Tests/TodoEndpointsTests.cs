using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace TodoApi.Tests;

// Tests share one database, so each works only with todos and people it created. The exception is the test that
// deletes every todo. It must stay in this class, where tests run one after another, so that it cannot delete the
// todos of a test that is still running.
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
        Assert.Equal("contract", json.GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.String, json.GetProperty("createdAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("completedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("archivedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("dueDate").ValueKind);
        Assert.Equal(JsonValueKind.False, json.GetProperty("pinned").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("assigneeId").ValueKind);
    }

    [Fact]
    public async Task Person_keeps_the_fields_other_services_use()
    {
        var response = await _api.PostAsJsonAsync("/api/people", new { name = "contract" }, Ct);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(JsonValueKind.Number, json.GetProperty("id").ValueKind);
        Assert.Equal("contract", json.GetProperty("name").GetString());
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
    public async Task Every_returned_todo_has_equal_text_and_title()
    {
        var created = await Send(HttpMethod.Post, "/api/todos", """{"text":"first"}""");
        AssertText("first", created);
        var id = created.GetProperty("id").GetInt32();
        AssertText("first", await _api.GetFromJsonAsync<JsonElement>($"/api/todos/{id}", Ct));

        AssertText("second", await Send(HttpMethod.Put, $"/api/todos/{id}", """{"text":"second","completed":true}"""));
        AssertText("second", await _api.GetFromJsonAsync<JsonElement>($"/api/todos/{id}", Ct));
        AssertText("second", await Listed(id, archived: false));

        Assert.Equal(HttpStatusCode.NoContent, await Archive(id));
        AssertText("second", await Listed(id, archived: true));
    }

    [Theory]
    [InlineData("""{"text":"  buy milk  "}""")]
    [InlineData("""{"title":"  buy milk  "}""")]
    [InlineData("""{"text":null,"title":"  buy milk  "}""")]
    [InlineData("""{"text":"buy milk","title":null}""")]
    [InlineData("""{"text":"buy milk","title":"other"}""")]
    [InlineData("""{"title":"other","text":"buy milk"}""")]
    [InlineData("""{"text":"buy milk","title":"   "}""")]
    public async Task Text_wins_and_title_is_used_only_when_text_is_missing_or_null(string body)
    {
        var todo = await Create();

        AssertText("buy milk", await Send(HttpMethod.Post, "/api/todos", body));
        AssertText("buy milk", await Send(HttpMethod.Put, $"/api/todos/{todo.Id}", body));
        AssertText("buy milk", await _api.GetFromJsonAsync<JsonElement>($"/api/todos/{todo.Id}", Ct));
    }

    [Fact]
    public async Task A_too_long_title_is_ignored_when_there_is_a_text()
    {
        var todo = await Create();
        var body = JsonSerializer.Serialize(new { text = "buy milk", title = new string('x', 201) });

        AssertText("buy milk", await Send(HttpMethod.Post, "/api/todos", body));
        AssertText("buy milk", await Send(HttpMethod.Put, $"/api/todos/{todo.Id}", body));
    }

    [Fact]
    public async Task Text_must_be_between_1_and_200_characters()
    {
        var todo = await Create();
        var tooLong = new string('x', 201);
        string[] bodies =
        [
            "{}",
            """{"text":null}""",
            """{"text":null,"title":null}""",
            """{"text":""}""",
            """{"text":"   "}""",
            JsonSerializer.Serialize(new { text = tooLong }),
            """{"text":"","title":"valid"}""",
            """{"text":"   ","title":"valid"}""",
            JsonSerializer.Serialize(new { text = tooLong, title = "valid" }),
            """{"title":"   "}""",
        ];
        foreach (var body in bodies)
        {
            await AssertInvalid(await SendRaw(HttpMethod.Post, "/api/todos", body));
            await AssertInvalid(await SendRaw(HttpMethod.Put, $"/api/todos/{todo.Id}", body));
        }
        Assert.Equal(todo.Title, (await Get(todo.Id)).Title);

        var longest = new string('x', 200);
        var valid = JsonSerializer.Serialize(new { text = longest });
        AssertText(longest, await Send(HttpMethod.Post, "/api/todos", valid));
        AssertText(longest, await Send(HttpMethod.Put, $"/api/todos/{todo.Id}", valid));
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
    public async Task Archiving_again_keeps_the_first_archive_time()
    {
        var todo = await Update(await Create(), completed: true);
        Assert.Equal(HttpStatusCode.NoContent, await Archive(todo.Id));
        var first = (await Get(todo.Id)).ArchivedAt;

        Assert.Equal(HttpStatusCode.NoContent, await Archive(todo.Id));

        Assert.NotNull(first);
        Assert.Equal(first, (await Get(todo.Id)).ArchivedAt);
    }

    [Fact]
    public async Task Pinning_and_unpinning_show_in_get_and_list_and_can_be_repeated()
    {
        var todo = await Create();

        foreach (var pinned in new[] { true, true, false, false })
        {
            Assert.Equal(HttpStatusCode.NoContent, pinned ? await Pin(todo.Id) : await Unpin(todo.Id));
            Assert.Equal(pinned, (await Get(todo.Id)).Pinned);
            Assert.Equal(pinned, (await List(archived: false)).Single(t => t.Id == todo.Id).Pinned);
        }
    }

    [Fact]
    public async Task A_pinned_todo_cannot_be_archived_until_it_is_unpinned()
    {
        var todo = await Update(await Create(), completed: true);
        Assert.Equal(HttpStatusCode.NoContent, await Pin(todo.Id));

        Assert.Equal(HttpStatusCode.Conflict, await Archive(todo.Id));
        Assert.Null((await Get(todo.Id)).ArchivedAt);
        Assert.Contains(await List(archived: false), t => t.Id == todo.Id);

        Assert.Equal(HttpStatusCode.NoContent, await Unpin(todo.Id));
        Assert.Equal(HttpStatusCode.NoContent, await Archive(todo.Id));
        Assert.Contains(await List(archived: true), t => t.Id == todo.Id);
    }

    [Fact]
    public async Task Pinning_an_archived_todo_returns_it_to_the_active_list()
    {
        var todo = await Update(await Create(), completed: true);
        Assert.Equal(HttpStatusCode.NoContent, await Archive(todo.Id));
        var archived = await Get(todo.Id);
        Assert.NotNull(archived.ArchivedAt);

        Assert.Equal(HttpStatusCode.NoContent, await Pin(todo.Id));

        var pinned = (await List(archived: false)).Single(t => t.Id == todo.Id);
        Assert.True(pinned.Pinned);
        Assert.Null(pinned.ArchivedAt);
        Assert.NotNull(pinned.CompletedAt);
        Assert.Equal(archived.CompletedAt, pinned.CompletedAt);
    }

    [Fact]
    public async Task Pinning_and_archiving_at_the_same_time_never_leaves_a_todo_both()
    {
        for (var i = 0; i < 20; i++)
        {
            var todo = await Update(await Create(), completed: true);

            var archive = Archive(todo.Id);
            var pin = Pin(todo.Id);

            // Either may win, but the todo always ends up pinned and active.
            Assert.Contains(await archive, new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict });
            Assert.Equal(HttpStatusCode.NoContent, await pin);
            var after = await Get(todo.Id);
            Assert.True(after.Pinned);
            Assert.Null(after.ArchivedAt);
        }
    }

    [Fact]
    public async Task Completing_and_reopening_keep_the_pin()
    {
        var todo = await Create();
        Assert.Equal(HttpStatusCode.NoContent, await Pin(todo.Id));

        foreach (var completed in new[] { true, false })
        {
            Assert.True((await Update(todo, completed)).Pinned);
            Assert.True((await Get(todo.Id)).Pinned);
        }
    }

    [Fact]
    public async Task Creating_a_person_trims_the_name_and_lists_the_person()
    {
        var response = await _api.PostAsJsonAsync("/api/people", new { name = "  Ada  " }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/people", response.Headers.Location?.ToString());
        var person = (await response.Content.ReadFromJsonAsync<Person>(Ct))!;
        var namesake = await CreatePerson("Ada");

        Assert.Equal("Ada", person.Name);
        Assert.NotEqual(person.Id, namesake.Id);
        var people = await ListPeople();
        Assert.Equal("Ada", people.Single(p => p.Id == person.Id).Name);
        Assert.Equal("Ada", people.Single(p => p.Id == namesake.Id).Name);
        Assert.Equal(people.Select(p => p.Id).Order(), people.Select(p => p.Id));
    }

    [Fact]
    public async Task Name_must_be_between_1_and_100_characters()
    {
        await AssertProblem("name", await _api.PostAsJsonAsync("/api/people", new { }, Ct));
        foreach (var name in new[] { null, "", "   ", new string('x', 101) })
            await AssertProblem("name", await _api.PostAsJsonAsync("/api/people", new { name }, Ct));

        Assert.Equal(100, (await CreatePerson(new string('x', 100))).Name.Length);
    }

    [Fact]
    public async Task Assigning_and_unassigning_show_in_get_and_list_and_can_be_repeated()
    {
        var todo = await Create();
        var first = (await CreatePerson()).Id;
        var second = (await CreatePerson()).Id;

        foreach (var assignee in new int?[] { null, first, first, second, null, null })
        {
            Assert.Equal(HttpStatusCode.NoContent, assignee is { } id ? await Assign(todo.Id, id) : await Unassign(todo.Id));
            Assert.Equal(assignee, (await Get(todo.Id)).AssigneeId);
            Assert.Equal(assignee, (await List(archived: false)).Single(t => t.Id == todo.Id).AssigneeId);
        }
    }

    [Fact]
    public async Task Assigning_and_unassigning_an_archived_todo_change_only_the_assignee()
    {
        var todo = await Update(await Create(), completed: true);
        Assert.Equal(HttpStatusCode.NoContent, await Archive(todo.Id));
        var before = await Get(todo.Id);
        var person = await CreatePerson();

        foreach (var assignee in new int?[] { person.Id, null })
        {
            Assert.Equal(HttpStatusCode.NoContent, assignee is { } id ? await Assign(todo.Id, id) : await Unassign(todo.Id));
            var after = (await List(archived: true)).Single(t => t.Id == todo.Id);
            Assert.Equal(assignee, after.AssigneeId);
            Assert.Equal(before.Title, after.Title);
            Assert.Equal(before.CompletedAt, after.CompletedAt);
            Assert.Equal(before.ArchivedAt, after.ArchivedAt);
        }
    }

    [Fact]
    public async Task Assigning_to_a_missing_or_unknown_person_is_rejected_and_keeps_the_assignee()
    {
        var todo = await Create();
        var person = await CreatePerson();
        Assert.Equal(HttpStatusCode.NoContent, await Assign(todo.Id, person.Id));

        var url = $"/api/todos/{todo.Id}/assign";
        await AssertProblem("personId", await _api.PostAsJsonAsync(url, new { }, Ct));
        await AssertProblem("personId", await _api.PostAsJsonAsync(url, new { personId = (int?)null }, Ct));
        await AssertProblem("personId", await _api.PostAsJsonAsync(url, new { personId = int.MaxValue }, Ct));

        Assert.Equal(person.Id, (await Get(todo.Id)).AssigneeId);
    }

    [Fact]
    public async Task Completing_archiving_reopening_and_pinning_keep_the_assignee()
    {
        var todo = await Create();
        var person = await CreatePerson();
        Assert.Equal(HttpStatusCode.NoContent, await Assign(todo.Id, person.Id));

        Assert.Equal(person.Id, (await Update(todo, completed: true)).AssigneeId);
        Assert.Equal(HttpStatusCode.NoContent, await Archive(todo.Id));
        Assert.Equal(person.Id, (await Get(todo.Id)).AssigneeId);
        Assert.Equal(person.Id, (await Update(todo, completed: false)).AssigneeId);
        Assert.Equal(HttpStatusCode.NoContent, await Pin(todo.Id));
        Assert.Equal(person.Id, (await Get(todo.Id)).AssigneeId);
        Assert.Equal(HttpStatusCode.NoContent, await Unpin(todo.Id));
        Assert.Equal(person.Id, (await Get(todo.Id)).AssigneeId);
    }

    [Fact]
    public async Task Deleting_a_person_keeps_their_todos_and_unassigns_them()
    {
        var active = await Create();
        var archived = await Update(await Create(), completed: true);
        var other = await Create();
        var person = await CreatePerson();
        var otherPerson = await CreatePerson();
        Assert.Equal(HttpStatusCode.NoContent, await Archive(archived.Id));
        Assert.Equal(HttpStatusCode.NoContent, await Assign(active.Id, person.Id));
        Assert.Equal(HttpStatusCode.NoContent, await Assign(archived.Id, person.Id));
        Assert.Equal(HttpStatusCode.NoContent, await Assign(other.Id, otherPerson.Id));

        Assert.Equal(HttpStatusCode.NoContent, await DeletePerson(person.Id));

        Assert.DoesNotContain(await ListPeople(), p => p.Id == person.Id);
        Assert.Null((await Get(active.Id)).AssigneeId);
        Assert.Null((await List(archived: true)).Single(t => t.Id == archived.Id).AssigneeId);
        Assert.Equal(otherPerson.Id, (await Get(other.Id)).AssigneeId);
        Assert.Equal(HttpStatusCode.NotFound, await DeletePerson(person.Id));
    }

    [Fact]
    public async Task Assigning_to_a_person_deleted_at_the_same_time_leaves_the_todo_unassigned()
    {
        for (var i = 0; i < 20; i++)
        {
            var todo = await Create();
            var person = await CreatePerson();

            var assign = Assign(todo.Id, person.Id);
            var delete = DeletePerson(person.Id);

            // Either may win, but the todo never keeps a person who is gone.
            Assert.Contains(await assign, new[] { HttpStatusCode.NoContent, HttpStatusCode.BadRequest });
            Assert.Equal(HttpStatusCode.NoContent, await delete);
            Assert.Null((await Get(todo.Id)).AssigneeId);
        }
    }

    [Fact]
    public async Task Delete_removes_the_todo()
    {
        var todo = await Create();

        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/todos/{todo.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.GetAsync($"/api/todos/{todo.Id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Deleting_all_removes_every_todo_and_can_be_repeated()
    {
        var open = await Create();
        var completed = await Update(await Create(), completed: true);
        var pinned = await Create();
        Assert.Equal(HttpStatusCode.NoContent, await Pin(pinned.Id));
        var archived = await Update(await Create(), completed: true);
        Assert.Equal(HttpStatusCode.NoContent, await Archive(archived.Id));

        var active = await List(archived: false);
        Assert.All(new[] { open, completed, pinned }, todo => Assert.Contains(active, t => t.Id == todo.Id));
        Assert.Contains(await List(archived: true), t => t.Id == archived.Id);

        // The second time there is nothing left to delete.
        for (var i = 0; i < 2; i++)
        {
            var response = await _api.DeleteAsync("/api/todos", Ct);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
            Assert.Empty(await List(archived: false));
            Assert.Empty(await List(archived: true));
        }

        var created = await Create("after clearing");
        Assert.Equal(created.Id, Assert.Single(await List(archived: false)).Id);
    }

    [Fact]
    public async Task Unknown_ids_return_404()
    {
        const string url = "/api/todos/2147483647";
        Assert.Equal(HttpStatusCode.NotFound, (await _api.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.DeleteAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await Archive(int.MaxValue));
        Assert.Equal(HttpStatusCode.NotFound, await Pin(int.MaxValue));
        Assert.Equal(HttpStatusCode.NotFound, await Unpin(int.MaxValue));
        Assert.Equal(HttpStatusCode.NotFound, await Assign(int.MaxValue, (await CreatePerson()).Id));
        Assert.Equal(HttpStatusCode.NotFound, await Assign(int.MaxValue, int.MaxValue));
        Assert.Equal(HttpStatusCode.NotFound, await Unassign(int.MaxValue));
        Assert.Equal(HttpStatusCode.NotFound, await DeletePerson(int.MaxValue));
        var update = await _api.PutAsJsonAsync(url, new { title = "x", completed = false }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
    }

    private static void AssertText(string expected, JsonElement todo)
    {
        Assert.Equal(expected, todo.GetProperty("text").GetString());
        Assert.Equal(expected, todo.GetProperty("title").GetString());
    }

    private static async Task AssertInvalid(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var errors = problem.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;
        Assert.Equal(2, errors.Count);
        Assert.Equal(["Text must be between 1 and 200 characters."], errors["text"]);
        Assert.Equal(["Title must be between 1 and 200 characters."], errors["title"]);
    }

    // Takes the body as JSON text, so that a test controls exactly which fields are present.
    private async Task<HttpResponseMessage> SendRaw(HttpMethod method, string url, string body) =>
        await _api.SendAsync(new HttpRequestMessage(method, url)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        }, Ct);

    private async Task<JsonElement> Send(HttpMethod method, string url, string body)
    {
        var response = await SendRaw(method, url, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<JsonElement> Listed(int id, bool archived)
    {
        var list = await _api.GetFromJsonAsync<JsonElement>($"/api/todos?archived={(archived ? "true" : "false")}", Ct);
        return list.EnumerateArray().Single(t => t.GetProperty("id").GetInt32() == id);
    }

    private async Task<Todo> Create(string title = "test") =>
        await Read(await _api.PostAsJsonAsync("/api/todos", new { title }, Ct));

    private async Task<Todo> Update(Todo todo, bool completed) =>
        await Read(await _api.PutAsJsonAsync($"/api/todos/{todo.Id}", new { title = todo.Title, completed }, Ct));

    private async Task<HttpStatusCode> Archive(int id) =>
        (await _api.PostAsync($"/api/todos/{id}/archive", null, Ct)).StatusCode;

    private async Task<HttpStatusCode> Pin(int id) =>
        (await _api.PostAsync($"/api/todos/{id}/pin", null, Ct)).StatusCode;

    private async Task<HttpStatusCode> Unpin(int id) =>
        (await _api.PostAsync($"/api/todos/{id}/unpin", null, Ct)).StatusCode;

    private async Task<HttpStatusCode> Assign(int id, int personId) =>
        (await _api.PostAsJsonAsync($"/api/todos/{id}/assign", new { personId }, Ct)).StatusCode;

    private async Task<HttpStatusCode> Unassign(int id) =>
        (await _api.PostAsync($"/api/todos/{id}/unassign", null, Ct)).StatusCode;

    private async Task<Person> CreatePerson(string name = "test")
    {
        var response = await _api.PostAsJsonAsync("/api/people", new { name }, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Person>(Ct))!;
    }

    private async Task<HttpStatusCode> DeletePerson(int id) =>
        (await _api.DeleteAsync($"/api/people/{id}", Ct)).StatusCode;

    private async Task<Person[]> ListPeople() => (await _api.GetFromJsonAsync<Person[]>("/api/people", Ct))!;

    private static async Task AssertProblem(string key, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(key, Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }

    private async Task<Todo> Get(int id) => (await _api.GetFromJsonAsync<Todo>($"/api/todos/{id}", Ct))!;

    private async Task<Todo[]> List(bool archived) =>
        (await _api.GetFromJsonAsync<Todo[]>($"/api/todos?archived={(archived ? "true" : "false")}", Ct))!;

    private static async Task<Todo> Read(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Todo>(Ct))!;
    }
}
