using Waypoint.Core.Domain;
using Xunit;

namespace Waypoint.Core.Tests.Domain;

public sealed class PlannerTests
{
    [Fact]
    public void StartRequiresAllDependenciesToBeComplete()
    {
        var planner = new Planner();
        var prerequisite = planner.Add("Prepare release notes");
        var release = planner.Add("Publish release");
        planner.AddDependency(release.Id, prerequisite.Id);

        var exception = Assert.Throws<PlannerException>(() => planner.Start(release.Id));
        Assert.Contains("dependencies", exception.Message, StringComparison.OrdinalIgnoreCase);

        planner.Start(prerequisite.Id);
        planner.Complete(prerequisite.Id);
        var started = planner.Start(release.Id);

        Assert.Equal(WorkItemStatus.InProgress, started.Status);
    }

    [Fact]
    public void DependencyGraphRejectsCyclesWithoutChangingExistingEdges()
    {
        var planner = new Planner();
        var first = planner.Add("First");
        var second = planner.Add("Second");
        planner.AddDependency(first.Id, second.Id);

        var exception = Assert.Throws<PlannerException>(() => planner.AddDependency(second.Id, first.Id));

        Assert.Contains("cycle", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(planner.Get(second.Id).Dependencies);
        Assert.Contains(second.Id, planner.Get(first.Id).Dependencies);
    }

    [Fact]
    public void WorkItemsFollowTheTodoInProgressDoneStateMachine()
    {
        var planner = new Planner();
        var item = planner.Add("Review pull request");

        Assert.Throws<PlannerException>(() => planner.Complete(item.Id));
        Assert.Equal(WorkItemStatus.InProgress, planner.Start(item.Id).Status);
        Assert.Equal(WorkItemStatus.Done, planner.Complete(item.Id).Status);
        Assert.Throws<PlannerException>(() => planner.Start(item.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AddRejectsBlankTitles(string title)
    {
        var planner = new Planner();

        Assert.Throws<PlannerException>(() => planner.Add(title));
    }
}
