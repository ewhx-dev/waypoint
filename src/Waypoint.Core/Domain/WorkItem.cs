using System.Collections.Immutable;

namespace Waypoint.Core.Domain;

public sealed class WorkItem
{
    internal WorkItem(
        Guid id,
        string title,
        string? description,
        WorkItemPriority priority,
        WorkItemStatus status,
        DateOnly? dueDate,
        DateTimeOffset createdAtUtc,
        IEnumerable<Guid> dependencies)
    {
        Id = id;
        Title = title;
        Description = description;
        Priority = priority;
        Status = status;
        DueDate = dueDate;
        CreatedAtUtc = createdAtUtc;
        Dependencies = dependencies.ToImmutableArray();
    }

    public Guid Id { get; }

    public string Title { get; }

    public string? Description { get; }

    public WorkItemPriority Priority { get; }

    public WorkItemStatus Status { get; }

    public DateOnly? DueDate { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public ImmutableArray<Guid> Dependencies { get; }

    internal WorkItem WithStatus(WorkItemStatus status) =>
        new(Id, Title, Description, Priority, status, DueDate, CreatedAtUtc, Dependencies);

    internal WorkItem WithDependency(Guid dependencyId) =>
        new(Id, Title, Description, Priority, Status, DueDate, CreatedAtUtc, Dependencies.Add(dependencyId));
}
