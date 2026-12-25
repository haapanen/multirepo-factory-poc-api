using Microsoft.EntityFrameworkCore;

namespace TodoApi;

public class Todo
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateOnly? DueDate { get; set; }
    public bool Pinned { get; set; }
}

public class TodoDb(DbContextOptions<TodoDb> options) : DbContext(options)
{
    public DbSet<Todo> Todos => Set<Todo>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Todo>().Property(t => t.Title).HasMaxLength(TodoEndpoints.MaxTitleLength);
        model.Entity<Todo>().Property(t => t.Pinned).HasDefaultValue(false);
    }
}
