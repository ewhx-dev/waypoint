using System.Globalization;
using System.Text;
using Waypoint.Core.Domain;
using Waypoint.Core.Persistence;

namespace Waypoint.Cli;

internal static class WaypointCommandLine
{
    private static readonly string[] KnownCommands = ["add", "list", "show", "depend", "start", "complete"];

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var parsed = ParseInvocation(args);
            if (parsed.ShowHelp)
            {
                WriteHelp();
                return 0;
            }

            var store = new JsonPlannerStore(parsed.DataFilePath ?? GetDefaultDataFilePath());
            return parsed.Command switch
            {
                "add" => await AddAsync(store, parsed.CommandArguments).ConfigureAwait(false),
                "list" => await ListAsync(store, parsed.CommandArguments).ConfigureAwait(false),
                "show" => await ShowAsync(store, parsed.CommandArguments).ConfigureAwait(false),
                "depend" => await AddDependencyAsync(store, parsed.CommandArguments).ConfigureAwait(false),
                "start" => await StartAsync(store, parsed.CommandArguments).ConfigureAwait(false),
                "complete" => await CompleteAsync(store, parsed.CommandArguments).ConfigureAwait(false),
                _ => throw new ArgumentException($"Unknown command '{parsed.Command}'.")
            };
        }
        catch (Exception exception) when (
            exception is PlannerException
                or ArgumentException
                or IOException
                or UnauthorizedAccessException
                or System.Text.Json.JsonException
                or TimeoutException)
        {
            Console.Error.WriteLine($"Error: {exception.Message}");
            return 2;
        }
    }

    private static async Task<int> AddAsync(JsonPlannerStore store, string[] arguments)
    {
        var parsed = ParseCommandArguments(arguments);
        EnsureKnownOptions(parsed.Options, "description", "priority", "due");
        var title = string.Join(' ', parsed.Positionals).Trim();
        if (title.Length == 0)
        {
            throw new ArgumentException("The add command requires a title.");
        }

        var description = GetOption(parsed.Options, "description");
        var priority = parsed.Options.TryGetValue("priority", out var priorityText)
            ? ParsePriority(priorityText)
            : WorkItemPriority.Normal;
        DateOnly? dueDate = parsed.Options.TryGetValue("due", out var dueDateText)
            ? ParseDueDate(dueDateText)
            : null;

        var item = await store.UpdateAsync(
            planner => planner.Add(title, description, priority, dueDate)).ConfigureAwait(false);

        Console.WriteLine($"Created {item.Id}  {item.Title}  [{Format(item.Priority)}]");
        return 0;
    }

    private static async Task<int> ListAsync(JsonPlannerStore store, string[] arguments)
    {
        var parsed = ParseCommandArguments(arguments);
        EnsureNoPositionals(parsed.Positionals);
        EnsureKnownOptions(parsed.Options, "status", "priority");

        var status = parsed.Options.TryGetValue("status", out var statusText)
            ? ParseStatus(statusText)
            : (WorkItemStatus?)null;
        var priority = parsed.Options.TryGetValue("priority", out var priorityText)
            ? ParsePriority(priorityText)
            : (WorkItemPriority?)null;

        var items = await store.ReadAsync(
            planner => planner.Items
                .Where(item => status is null || item.Status == status)
                .Where(item => priority is null || item.Priority == priority)
                .OrderBy(item => item.Status)
                .ThenBy(item => item.DueDate is null)
                .ThenBy(item => item.DueDate)
                .ThenByDescending(item => item.Priority)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ToArray()).ConfigureAwait(false);

        if (items.Length == 0)
        {
            Console.WriteLine("No work items found.");
            return 0;
        }

        Console.WriteLine($"{"ID",-36} {"STATUS",-11} {"PRIORITY",-8} {"DUE",-10} TITLE");
        foreach (var item in items)
        {
            var dueDate = item.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-";
            Console.WriteLine(
                $"{item.Id,-36} {Format(item.Status),-11} {Format(item.Priority),-8} " +
                $"{dueDate,-10} {item.Title}");
        }

        Console.WriteLine($"\n{items.Length} work item(s).");
        return 0;
    }

    private static async Task<int> ShowAsync(JsonPlannerStore store, string[] arguments)
    {
        var parsed = ParseCommandArguments(arguments);
        EnsureNoOptions(parsed.Options);
        if (parsed.Positionals.Length != 1)
        {
            throw new ArgumentException("The show command requires exactly one work item ID.");
        }

        var id = ParseId(parsed.Positionals[0]);
        var details = await store.ReadAsync(
            planner =>
            {
                var item = planner.Get(id);
                var dependencies = item.Dependencies
                    .Select(planner.Get)
                    .Select(dependency => $"{dependency.Id}  {dependency.Title} [{Format(dependency.Status)}]")
                    .ToArray();
                return (Item: item, Dependencies: dependencies);
            }).ConfigureAwait(false);

        Console.WriteLine($"ID:          {details.Item.Id}");
        Console.WriteLine($"Title:       {details.Item.Title}");
        Console.WriteLine($"Status:      {Format(details.Item.Status)}");
        Console.WriteLine($"Priority:    {Format(details.Item.Priority)}");
        Console.WriteLine($"Due date:    {details.Item.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-"}");
        Console.WriteLine($"Created:     {details.Item.CreatedAtUtc:O}");
        Console.WriteLine($"Description: {details.Item.Description ?? "-"}");
        Console.WriteLine("Depends on:");

        if (details.Dependencies.Length == 0)
        {
            Console.WriteLine("  (none)");
        }
        else
        {
            foreach (var dependency in details.Dependencies)
            {
                Console.WriteLine($"  {dependency}");
            }
        }

        return 0;
    }

    private static async Task<int> AddDependencyAsync(JsonPlannerStore store, string[] arguments)
    {
        var parsed = ParseCommandArguments(arguments);
        EnsureNoOptions(parsed.Options);
        if (parsed.Positionals.Length != 2)
        {
            throw new ArgumentException("The depend command requires a work item ID and a dependency ID.");
        }

        var workItemId = ParseId(parsed.Positionals[0]);
        var dependencyId = ParseId(parsed.Positionals[1]);
        var item = await store.UpdateAsync(
            planner => planner.AddDependency(workItemId, dependencyId)).ConfigureAwait(false);

        Console.WriteLine($"Added dependency to {item.Id}  {item.Title}");
        return 0;
    }

    private static async Task<int> StartAsync(JsonPlannerStore store, string[] arguments)
    {
        var id = ParseSingleIdCommand(arguments, "start");
        var item = await store.UpdateAsync(planner => planner.Start(id)).ConfigureAwait(false);
        Console.WriteLine($"Started {item.Id}  {item.Title}");
        return 0;
    }

    private static async Task<int> CompleteAsync(JsonPlannerStore store, string[] arguments)
    {
        var id = ParseSingleIdCommand(arguments, "complete");
        var item = await store.UpdateAsync(planner => planner.Complete(id)).ConfigureAwait(false);
        Console.WriteLine($"Completed {item.Id}  {item.Title}");
        return 0;
    }

    private static Guid ParseSingleIdCommand(string[] arguments, string command)
    {
        var parsed = ParseCommandArguments(arguments);
        EnsureNoOptions(parsed.Options);
        if (parsed.Positionals.Length != 1)
        {
            throw new ArgumentException($"The {command} command requires exactly one work item ID.");
        }

        return ParseId(parsed.Positionals[0]);
    }

    private static Invocation ParseInvocation(string[] args)
    {
        var arguments = args.ToList();
        if (arguments.Count == 0 || arguments.Any(argument => argument is "--help" or "-h"))
        {
            return Invocation.Help;
        }

        string? dataFilePath = null;
        if (arguments[0] == "--data-file")
        {
            if (arguments.Count < 3 || string.IsNullOrWhiteSpace(arguments[1]))
            {
                throw new ArgumentException("--data-file must be followed by a path and a command.");
            }

            dataFilePath = arguments[1];
            arguments.RemoveRange(0, 2);
        }
        else if (arguments[0].StartsWith("--data-file=", StringComparison.Ordinal))
        {
            dataFilePath = arguments[0]["--data-file=".Length..];
            if (string.IsNullOrWhiteSpace(dataFilePath) || arguments.Count < 2)
            {
                throw new ArgumentException("--data-file must include a path and a command.");
            }

            arguments.RemoveAt(0);
        }

        var command = arguments[0].ToLowerInvariant();
        if (!KnownCommands.Contains(command, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unknown command '{command}'. Run 'waypoint --help' to see available commands.");
        }

        return new Invocation(command, dataFilePath, arguments.Skip(1).ToArray(), false);
    }

    private static ParsedArguments ParseCommandArguments(string[] arguments)
    {
        var positionals = new List<string>();
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                positionals.Add(argument);
                continue;
            }

            var separatorIndex = argument.IndexOf('=');
            var name = separatorIndex >= 0 ? argument[2..separatorIndex] : argument[2..];
            if (name.Length == 0)
            {
                throw new ArgumentException("An option name cannot be empty.");
            }

            string value;
            if (separatorIndex >= 0)
            {
                value = argument[(separatorIndex + 1)..];
            }
            else
            {
                if (index + 1 >= arguments.Length || arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Option '--{name}' requires a value.");
                }

                value = arguments[++index];
            }

            if (!options.TryAdd(name, value))
            {
                throw new ArgumentException($"Option '--{name}' was specified more than once.");
            }
        }

        return new ParsedArguments(positionals.ToArray(), options);
    }

    private static WorkItemPriority ParsePriority(string value) =>
        value.ToLowerInvariant() switch
        {
            "low" => WorkItemPriority.Low,
            "normal" => WorkItemPriority.Normal,
            "high" => WorkItemPriority.High,
            "urgent" => WorkItemPriority.Urgent,
            _ => throw new ArgumentException($"'{value}' is not a valid priority. Use low, normal, high, or urgent.")
        };

    private static WorkItemStatus ParseStatus(string value) =>
        value.ToLowerInvariant() switch
        {
            "todo" => WorkItemStatus.Todo,
            "in-progress" => WorkItemStatus.InProgress,
            "done" => WorkItemStatus.Done,
            _ => throw new ArgumentException($"'{value}' is not a valid status. Use todo, in-progress, or done.")
        };

    private static DateOnly ParseDueDate(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new ArgumentException($"'{value}' is not a valid due date. Use YYYY-MM-DD.");

    private static Guid ParseId(string value) =>
        Guid.TryParse(value, out var id)
            ? id
            : throw new ArgumentException($"'{value}' is not a valid work item ID.");

    private static string? GetOption(IReadOnlyDictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) ? value : null;

    private static void EnsureKnownOptions(IReadOnlyDictionary<string, string> options, params string[] allowed)
    {
        var allowedSet = allowed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = options.Keys.FirstOrDefault(name => !allowedSet.Contains(name));
        if (unknown is not null)
        {
            throw new ArgumentException($"Unknown option '--{unknown}'.");
        }
    }

    private static void EnsureNoOptions(IReadOnlyDictionary<string, string> options)
    {
        if (options.Count > 0)
        {
            throw new ArgumentException($"Option '--{options.Keys.First()}' is not supported for this command.");
        }
    }

    private static void EnsureNoPositionals(IReadOnlyCollection<string> positionals)
    {
        if (positionals.Count > 0)
        {
            throw new ArgumentException($"Unexpected argument '{positionals.First()}'.");
        }
    }

    private static string GetDefaultDataFilePath()
    {
        var configuredPath = Environment.GetEnvironmentVariable("WAYPOINT_DATA_FILE");
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return configuredPath;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Waypoint",
            "work-items.json");
    }

    private static string Format(WorkItemStatus status) =>
        status switch
        {
            WorkItemStatus.Todo => "todo",
            WorkItemStatus.InProgress => "in-progress",
            WorkItemStatus.Done => "done",
            _ => status.ToString().ToLowerInvariant()
        };

    private static string Format(WorkItemPriority priority) => priority.ToString().ToLowerInvariant();

    private static void WriteHelp()
    {
        var help = new StringBuilder()
            .AppendLine("Waypoint — a dependency-aware work planner")
            .AppendLine()
            .AppendLine("Usage:")
            .AppendLine("  waypoint [--data-file PATH] <command> [arguments]")
            .AppendLine()
            .AppendLine("Commands:")
            .AppendLine("  add <title> [--description TEXT] [--priority LEVEL] [--due YYYY-MM-DD]")
            .AppendLine("  list [--status todo|in-progress|done] [--priority low|normal|high|urgent]")
            .AppendLine("  show <id>")
            .AppendLine("  depend <work-item-id> <dependency-id>")
            .AppendLine("  start <id>")
            .AppendLine("  complete <id>")
            .AppendLine()
            .AppendLine("Priority levels: low, normal, high, urgent.")
            .AppendLine("The data file defaults to the platform's local application data directory.")
            .AppendLine("Set WAYPOINT_DATA_FILE or use the global --data-file option to select another file.")
            .ToString();

        Console.Write(help);
    }

    private sealed record Invocation(
        string Command,
        string? DataFilePath,
        string[] CommandArguments,
        bool ShowHelp)
    {
        public static Invocation Help { get; } = new(string.Empty, null, [], true);
    }

    private sealed record ParsedArguments(
        string[] Positionals,
        IReadOnlyDictionary<string, string> Options);
}
