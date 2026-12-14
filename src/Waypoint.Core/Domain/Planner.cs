namespace Waypoint.Core.Domain;

public sealed class Planner
{
    public const int MaximumTitleLength = 160;
    public const int MaximumDescriptionLength = 4_000;

    private readonly Dictionary<Guid, WorkItem> _items = [];
    private readonly TimeProvider _timeProvider;

    public Planner(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public int Count => _items.Count;

    public IReadOnlyList<WorkItem> Items =>
        _items.Values
            .OrderBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.Id)
            .ToArray();

    public WorkItem Add(
        string title,
        string? description = null,
        WorkItemPriority priority = WorkItemPriority.Normal,
        DateOnly? dueDate = null)
    {
        var normalizedTitle = title?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedTitle))
        {
            throw new PlannerException("A work item title cannot be empty.");
        }

        if (normalizedTitle.Length > MaximumTitleLength)
        {
            throw new PlannerException($"A work item title cannot exceed {MaximumTitleLength} characters.");
        }

        if (!Enum.IsDefined(priority))
        {
            throw new PlannerException($"'{priority}' is not a valid priority.");
        }

        var normalizedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (normalizedDescription?.Length > MaximumDescriptionLength)
        {
            throw new PlannerException($"A description cannot exceed {MaximumDescriptionLength} characters.");
        }

        var item = new WorkItem(
            Guid.NewGuid(),
            normalizedTitle,
            normalizedDescription,
            priority,
            WorkItemStatus.Todo,
            dueDate,
            _timeProvider.GetUtcNow(),
            []);

        _items.Add(item.Id, item);
        return item;
    }

    public WorkItem Get(Guid id) =>
        _items.TryGetValue(id, out var item)
            ? item
            : throw new PlannerException($"Work item '{id}' was not found.");

    public WorkItem AddDependency(Guid workItemId, Guid dependencyId)
    {
        var workItem = Get(workItemId);
        var dependency = Get(dependencyId);
        EnsureTodo(workItem, "change the dependencies of");

        if (workItemId == dependencyId)
        {
            throw new PlannerException("A work item cannot depend on itself.");
        }

        if (workItem.Dependencies.Contains(dependencyId))
        {
            return workItem;
        }

        if (HasDependencyPath(dependencyId, workItemId))
        {
            throw new PlannerException("This dependency would create a cycle.");
        }

        var updated = workItem.WithDependency(dependencyId);
        _items[workItemId] = updated;
        return updated;
    }

    public WorkItem Start(Guid id)
    {
        var item = Get(id);
        EnsureTodo(item, "start");

        var incompleteDependencies = item.Dependencies
            .Select(Get)
            .Where(dependency => dependency.Status != WorkItemStatus.Done)
            .Select(dependency => dependency.Title)
            .ToArray();

        if (incompleteDependencies.Length > 0)
        {
            throw new PlannerException(
                $"Cannot start '{item.Title}' until its dependencies are complete: " +
                string.Join(", ", incompleteDependencies) + ".");
        }

        return SetStatus(item, WorkItemStatus.InProgress);
    }

    public WorkItem Complete(Guid id)
    {
        var item = Get(id);
        if (item.Status != WorkItemStatus.InProgress)
        {
            throw new PlannerException($"Only work items in progress can be completed; '{item.Title}' is {Format(item.Status)}.");
        }

        return SetStatus(item, WorkItemStatus.Done);
    }

    internal static Planner Restore(IEnumerable<WorkItem> items)
    {
        var planner = new Planner();

        foreach (var item in items)
        {
            ValidateRestoredItem(item);
            if (!planner._items.TryAdd(item.Id, item))
            {
                throw new PlannerException($"The saved planner contains duplicate work item ID '{item.Id}'.");
            }
        }

        foreach (var item in planner._items.Values)
        {
            foreach (var dependencyId in item.Dependencies)
            {
                if (!planner._items.ContainsKey(dependencyId))
                {
                    throw new PlannerException(
                        $"Work item '{item.Id}' refers to missing dependency '{dependencyId}'.");
                }

                if (dependencyId == item.Id)
                {
                    throw new PlannerException($"Work item '{item.Id}' cannot depend on itself.");
                }
            }
        }

        planner.ValidateAcyclicGraph();

        foreach (var item in planner._items.Values.Where(item => item.Status != WorkItemStatus.Todo))
        {
            if (item.Dependencies
                .Select(dependencyId => planner._items[dependencyId])
                .Any(dependency => dependency.Status != WorkItemStatus.Done))
            {
                throw new PlannerException(
                    $"Saved work item '{item.Id}' has incomplete dependencies but is already {Format(item.Status)}.");
            }
        }

        return planner;
    }

    private static void ValidateRestoredItem(WorkItem item)
    {
        if (item.Id == Guid.Empty)
        {
            throw new PlannerException("A saved work item has an empty ID.");
        }

        if (string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > MaximumTitleLength)
        {
            throw new PlannerException($"Saved work item '{item.Id}' has an invalid title.");
        }

        if (item.Description?.Length > MaximumDescriptionLength)
        {
            throw new PlannerException($"Saved work item '{item.Id}' has an overlong description.");
        }

        if (!Enum.IsDefined(item.Priority) || !Enum.IsDefined(item.Status))
        {
            throw new PlannerException($"Saved work item '{item.Id}' has an invalid priority or status.");
        }

        if (item.CreatedAtUtc.Offset != TimeSpan.Zero)
        {
            throw new PlannerException($"Saved work item '{item.Id}' has a non-UTC creation time.");
        }

        if (item.Dependencies.IsDefault || item.Dependencies.Distinct().Count() != item.Dependencies.Length)
        {
            throw new PlannerException($"Saved work item '{item.Id}' has invalid dependencies.");
        }
    }

    private WorkItem SetStatus(WorkItem item, WorkItemStatus status)
    {
        var updated = item.WithStatus(status);
        _items[item.Id] = updated;
        return updated;
    }

    private bool HasDependencyPath(Guid startId, Guid targetId)
    {
        var pending = new Stack<Guid>();
        var visited = new HashSet<Guid>();
        pending.Push(startId);

        while (pending.TryPop(out var currentId))
        {
            if (currentId == targetId)
            {
                return true;
            }

            if (!visited.Add(currentId))
            {
                continue;
            }

            foreach (var dependencyId in Get(currentId).Dependencies)
            {
                pending.Push(dependencyId);
            }
        }

        return false;
    }

    private void ValidateAcyclicGraph()
    {
        var visiting = new HashSet<Guid>();
        var visited = new HashSet<Guid>();

        foreach (var id in _items.Keys)
        {
            Visit(id);
        }

        void Visit(Guid id)
        {
            if (visited.Contains(id))
            {
                return;
            }

            if (!visiting.Add(id))
            {
                throw new PlannerException("The saved planner contains a dependency cycle.");
            }

            foreach (var dependencyId in _items[id].Dependencies)
            {
                Visit(dependencyId);
            }

            visiting.Remove(id);
            visited.Add(id);
        }
    }

    private static void EnsureTodo(WorkItem item, string action)
    {
        if (item.Status != WorkItemStatus.Todo)
        {
            throw new PlannerException(
                $"Cannot {action} work item '{item.Title}' because it is already {Format(item.Status)}.");
        }
    }

    private static string Format(WorkItemStatus status) =>
        status switch
        {
            WorkItemStatus.Todo => "to do",
            WorkItemStatus.InProgress => "in progress",
            WorkItemStatus.Done => "done",
            _ => status.ToString()
        };
}
