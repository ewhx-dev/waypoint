using Waypoint.Core.Domain;
using Waypoint.Core.Persistence;
using Xunit;

namespace Waypoint.Core.Tests.Persistence;

public sealed class JsonPlannerStoreTests
{
    [Fact]
    public async Task StoreRoundTripsWorkItemsAndTheirDependencies()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonPlannerStore(Path.Combine(directory, "planner.json"));
            var prerequisite = await store.UpdateAsync(planner => planner.Add("Write changelog"));
            await store.UpdateAsync(planner => planner.Start(prerequisite.Id));
            await store.UpdateAsync(planner => planner.Complete(prerequisite.Id));
            var release = await store.UpdateAsync(planner => planner.Add(
                "Publish package",
                description: "Ship the validated release.",
                priority: WorkItemPriority.High,
                dueDate: new DateOnly(2026, 12, 31)));
            await store.UpdateAsync(planner => planner.AddDependency(release.Id, prerequisite.Id));

            var restored = await store.ReadAsync(planner => planner.Get(release.Id));

            Assert.Equal("Publish package", restored.Title);
            Assert.Equal("Ship the validated release.", restored.Description);
            Assert.Equal(WorkItemPriority.High, restored.Priority);
            Assert.Equal(new DateOnly(2026, 12, 31), restored.DueDate);
            Assert.Contains(prerequisite.Id, restored.Dependencies);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ConcurrentUpdatesFromSeparateStoreInstancesAreNotLost()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var filePath = Path.Combine(directory, "planner.json");
            var stores = Enumerable.Range(0, 24)
                .Select(_ => new JsonPlannerStore(filePath))
                .ToArray();

            await Task.WhenAll(stores.Select((store, index) =>
                store.UpdateAsync(planner => planner.Add($"Task {index}"))));

            var items = await new JsonPlannerStore(filePath).ReadAsync(planner => planner.Items);

            Assert.Equal(stores.Length, items.Count);
            Assert.Equal(stores.Length, items.Select(item => item.Title).Distinct().Count());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task StoreRejectsAnUnsupportedSchemaVersion()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var filePath = Path.Combine(directory, "planner.json");
            await File.WriteAllTextAsync(filePath, """{"version":99,"items":[]}""");
            var store = new JsonPlannerStore(filePath);

            var exception = await Assert.ThrowsAsync<InvalidDataException>(
                () => store.ReadAsync(planner => planner.Count));

            Assert.Contains("Unsupported data file version", exception.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "waypoint-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
