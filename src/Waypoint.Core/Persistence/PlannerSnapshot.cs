using Waypoint.Core.Domain;

namespace Waypoint.Core.Persistence;

internal sealed class PlannerSnapshot
{
    public int Version { get; init; }

    public List<PersistedWorkItem> Items { get; init; } = [];

    public static PlannerSnapshot From(Planner planner) =>
        new()
        {
            Version = JsonPlannerStore.CurrentSchemaVersion,
            Items = planner.Items.Select(PersistedWorkItem.From).ToList()
        };

    public Planner ToPlanner()
    {
        if (Version != JsonPlannerStore.CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported data file version {Version}; expected {JsonPlannerStore.CurrentSchemaVersion}.");
        }

        if (Items is null)
        {
            throw new InvalidDataException("The data file does not contain a valid work item list.");
        }

        var workItems = new List<WorkItem>(Items.Count);
        foreach (var item in Items)
        {
            if (item is null || item.Dependencies is null)
            {
                throw new InvalidDataException("The data file contains an incomplete work item.");
            }

            workItems.Add(item.ToWorkItem());
        }

        return Planner.Restore(workItems);
    }
}

internal sealed class PersistedWorkItem
{
    public Guid Id { get; init; }

    public string Title { get; init; } = string.Empty;

    public string? Description { get; init; }

    public WorkItemPriority Priority { get; init; }

    public WorkItemStatus Status { get; init; }

    public DateOnly? DueDate { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public List<Guid> Dependencies { get; init; } = [];

    public static PersistedWorkItem From(WorkItem item) =>
        new()
        {
            Id = item.Id,
            Title = item.Title,
            Description = item.Description,
            Priority = item.Priority,
            Status = item.Status,
            DueDate = item.DueDate,
            CreatedAtUtc = item.CreatedAtUtc,
            Dependencies = item.Dependencies.ToList()
        };

    public WorkItem ToWorkItem() =>
        new(Id, Title, Description, Priority, Status, DueDate, CreatedAtUtc, Dependencies);
}
