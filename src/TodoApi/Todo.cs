using Microsoft.EntityFrameworkCore;

namespace TodoApi;

public class Todo
{
    public int Id { get; set; }
    public required string Title { get; set; }
    // The API's new name for the title. It has no setter, so EF Core does not store it; the column stays "Title".
    public string Text => Title;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateOnly? DueDate { get; set; }
    public bool Pinned { get; set; }
    public int? AssigneeId { get; set; }
}

public class TodoDb(DbContextOptions<TodoDb> options) : DbContext(options)
{
    public DbSet<Todo> Todos => Set<Todo>();
    public DbSet<Person> People => Set<Person>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Todo>().Property(t => t.Title).HasMaxLength(TodoEndpoints.MaxTitleLength);
        model.Entity<Todo>().Property(t => t.Pinned).HasDefaultValue(false);
        model.Entity<Todo>().HasOne<Person>().WithMany().HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.SetNull);
        model.Entity<Person>().Property(p => p.Name).HasMaxLength(PersonEndpoints.MaxNameLength);
    }
}
