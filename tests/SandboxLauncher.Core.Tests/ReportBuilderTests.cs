using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Tracking;
using static SandboxLauncher.Core.Tests.Build;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class ReportBuilderTests
{
    [TestMethod]
    public void AddedService_MappedFromDiff_NameKeyKindAndVisibleDetails()
    {
        var before = Snapshot("before");
        var after = Snapshot("after", Morning.AddMinutes(1), Item(ItemCategory.Service, "FooSvc",
            (Props.ServiceName, "FooSvc"), (Props.ImagePath, @"C:\foo.exe"), (Props.StartType, "Automatic")));

        var change = ReportBuilder.FromDiff(SnapshotDiffer.Compare(before, after)).Single();

        Assert.AreEqual((ItemCategory.Service, ChangeKind.Added, "FooSvc", "FooSvc"), (change.Category, change.Kind, change.Name, change.Key));
        CollectionAssert.AreEqual(
            new[] { new ReportDetail("Start type", "Automatic"), new ReportDetail("Program", @"C:\foo.exe") },
            change.Details);
    }

    [TestMethod]
    public void ModifiedService_MappedFromDiff_DetailShowsOldAndNew()
    {
        var before = Snapshot("before", Item(ItemCategory.Service, "Foo", (Props.StartType, "Manual")));
        var after = Snapshot("after", Morning.AddMinutes(1), Item(ItemCategory.Service, "Foo", (Props.StartType, "Automatic")));

        var change = ReportBuilder.FromDiff(SnapshotDiffer.Compare(before, after)).Single();

        Assert.AreEqual(ChangeKind.Modified, change.Kind);
        Assert.AreEqual(new ReportDetail("Start type", "Manual → Automatic"), change.Details.Single());
    }

    [TestMethod]
    public void RemovedItem_MappedFromDiff_KeptAsRemoved()
    {
        var before = Snapshot("before", Item(ItemCategory.StartupEntry, @"HKCU\Run|Foo", (Props.Command, "foo.exe")));
        var after = Snapshot("after", Morning.AddMinutes(1));

        var change = ReportBuilder.FromDiff(SnapshotDiffer.Compare(before, after)).Single();

        Assert.AreEqual((ChangeKind.Removed, "Command", "foo.exe"), (change.Kind, change.Details.Single().Name, change.Details.Single().Value));
    }

    [TestMethod]
    public void SameProblemInBothSnapshots_Collected_ListedOnce()
    {
        var before = Snapshot("before");
        var after = Snapshot("after");
        before.Problems.Add(new CollectorProblem(ItemCategory.ScheduledTask, "Access denied"));
        after.Problems.Add(new CollectorProblem(ItemCategory.ScheduledTask, "Access denied"));
        after.Problems.Add(new CollectorProblem(ItemCategory.Driver, "Timed out"));

        var problems = ReportBuilder.Problems(before, after);

        CollectionAssert.AreEqual(new[] { "Scheduled tasks: Access denied", "Drivers: Timed out" }, problems);
    }
}
