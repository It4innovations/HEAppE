using System.Collections.Generic;
using System.Reflection;
using FluentAssertions;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using Xunit;

namespace HEAppE.BusinessLogicTier.Tests;

[Trait("Category", "Unit")]
public class JobStateByTasksTests
{
    // JobManagementLogic is internal; invoke the static helper via reflection.
    private static readonly MethodInfo UpdateJobStateByTasks = typeof(HEAppE.BusinessLogicTier.Factory.LogicFactory).Assembly
        .GetType("HEAppE.BusinessLogicTier.Logic.JobManagement.JobManagementLogic", throwOnError: true)!
        .GetMethod("UpdateJobStateByTasks", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static bool Invoke(SubmittedJobInfo job) => (bool)UpdateJobStateByTasks.Invoke(null, new object[] { job })!;

    private static SubmittedJobInfo Job(JobState jobState, params TaskState[] taskStates)
    {
        var tasks = new List<SubmittedTaskInfo>();
        foreach (var state in taskStates)
            tasks.Add(new SubmittedTaskInfo { State = state });
        return new SubmittedJobInfo { State = jobState, Tasks = tasks };
    }

    [Fact]
    public void ReturnsTrue_WhenJobStateChanges()
    {
        var job = Job(JobState.Queued, TaskState.Running, TaskState.Running);

        Invoke(job).Should().BeTrue();
        job.State.Should().Be(JobState.Running);
    }

    [Fact]
    public void ReturnsFalse_WhenJobStateUnchanged()
    {
        var job = Job(JobState.Running, TaskState.Running);

        Invoke(job).Should().BeFalse();
        job.State.Should().Be(JobState.Running);
    }

    [Fact]
    public void ReturnsTrue_WhenAnyTaskFailedAfterAllFinished()
    {
        var job = Job(JobState.Running, TaskState.Finished, TaskState.Failed);

        Invoke(job).Should().BeTrue();
        job.State.Should().Be(JobState.Failed);
    }
}
