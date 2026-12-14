# Waypoint

Waypoint is a local-first, dependency-aware work planner for the command line. It keeps a small, explicit workflow model and stores your plan as a versioned JSON document on your own machine.

## Features

- Track work items with descriptions, priorities, due dates, and lifecycle status.
- Express prerequisite relationships and prevent dependency cycles.
- Enforce workflow transitions: a task can start only after all of its prerequisites are done.
- Persist updates atomically and coordinate concurrent CLI processes to avoid lost writes.
- Filter and inspect work from a portable command-line interface.
- Run the core and its tests without third-party runtime dependencies.

## Requirements

- .NET 10 SDK

## Build and test

```powershell
dotnet restore Waypoint.sln
dotnet build Waypoint.sln --configuration Release --no-restore
dotnet test Waypoint.sln --configuration Release --no-build
```

## Run from source

```powershell
dotnet run --project src/Waypoint.Cli -- add "Draft release notes" --priority high --due 2026-12-31
dotnet run --project src/Waypoint.Cli -- list
```

Use the built executable or `dotnet run --project src/Waypoint.Cli -- ...` for the commands below.

## Commands

```text
waypoint [--data-file PATH] add <title> [--description TEXT] [--priority LEVEL] [--due YYYY-MM-DD]
waypoint [--data-file PATH] list [--status todo|in-progress|done] [--priority low|normal|high|urgent]
waypoint [--data-file PATH] show <id>
waypoint [--data-file PATH] depend <work-item-id> <dependency-id>
waypoint [--data-file PATH] start <id>
waypoint [--data-file PATH] complete <id>
```

Titles can contain spaces. Options accept either `--name value` or `--name=value`. The default priority is `normal`. IDs printed by `add` and `list` can be passed directly to the other commands.

### Example workflow

```powershell
$plan = "--data-file", ".\demo-waypoint.json"
dotnet run --project src/Waypoint.Cli -- @plan add "Design the API" --priority high
dotnet run --project src/Waypoint.Cli -- @plan add "Implement the API" --priority urgent
dotnet run --project src/Waypoint.Cli -- @plan list
```

Add a prerequisite with `depend <work-item-id> <dependency-id>`, then start and complete the prerequisite before starting its dependent task.

## Data location

By default, Waypoint stores its versioned JSON file in the platform's local application data directory under `Waypoint/work-items.json`. Set `WAYPOINT_DATA_FILE` or pass `--data-file PATH` before a command to choose a different location. The application creates parent directories as needed.

Updates are serialized through an exclusive companion lock file and written to a temporary file before being atomically moved into place. Malformed files and unsupported schema versions fail explicitly rather than silently replacing user data. Back up the JSON file before editing it manually.

## Architecture

- `Waypoint.Core` contains the workflow rules, immutable work-item model, and JSON storage boundary.
- `Waypoint.Cli` is a thin command-line interface over the core.
- `Waypoint.Core.Tests` covers workflow invariants, persistence, and concurrent writers.

The core has no third-party runtime dependencies. The test project uses xUnit.

## License

Waypoint is distributed under the MIT License. See [LICENSE](LICENSE).
