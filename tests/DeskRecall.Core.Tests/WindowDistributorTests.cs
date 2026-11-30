using DeskRecall.Core.Desktops;
using DeskRecall.Core.Models;
using DeskRecall.Core.Rules;
using DeskRecall.Core.Settings;
using Xunit;

namespace DeskRecall.Core.Tests;

public class WindowDistributorTests
{
    [Fact]
    public void Profile_moves_all_open_windows_of_an_app_with_one_destination()
    {
        var windows = new FakeWindows();
        windows.Add(T.W("code", "Projekt A", handle: 1));
        windows.Add(T.W("code", "Projekt B", handle: 2));
        windows.Add(T.W("notepad", handle: 3));
        var desktops = new FakeVirtualDesktops("Desktop 1", "Arbeit");
        var profile = new SessionSnapshot { Windows = { T.W("code", "Alter Titel", desktop: 1), T.W("steam", desktop: 1) } };
        var distributor = new WindowDistributor(windows, desktops, new RuleEngine(Array.Empty<AppRule>()));

        var report = distributor.Distribute(profile, new AppSettings(), CancellationToken.None);

        Assert.Equal(new[] { "move 1->1", "move 2->1" }, desktops.Calls);
        Assert.Equal(2, report.Items.Count(i => i.Status == DistributionStatus.Moved));
        Assert.Equal(DistributionStatus.Unassigned, Assert.Single(report.Items, i => i.Window.Handle == 3).Status);
        Assert.Empty(windows.Applied);
        Assert.Empty(windows.Closed);
        Assert.Empty(windows.Focused);
    }

    [Fact]
    public void Profile_matches_distinct_titles_and_leaves_ambiguous_or_pinned_windows_in_place()
    {
        var windows = new FakeWindows();
        windows.Add(T.W("chrome", "Arbeit", handle: 8));
        windows.Add(T.W("chrome", "Neuer Tab", handle: 9));
        var pinned = T.W("chrome", "Privat", handle: 10);
        pinned.IsPinned = true;
        windows.Add(pinned);
        var desktops = new FakeVirtualDesktops("Arbeit", "Privat");
        var profile = new SessionSnapshot { Windows = { T.W("chrome", "Arbeit"), T.W("chrome", "Privat", desktop: 1) } };
        var distributor = new WindowDistributor(windows, desktops, new RuleEngine(Array.Empty<AppRule>()));

        var report = distributor.Distribute(profile, new AppSettings(), CancellationToken.None);

        Assert.Equal(new[] { "move 8->0" }, desktops.Calls);
        Assert.Equal(DistributionStatus.Unassigned, Assert.Single(report.Items, i => i.Window.Handle == 9).Status);
        Assert.DoesNotContain(report.Items, i => i.Window.Handle == 10);
    }

    [Fact]
    public void Live_assignment_only_applies_to_the_new_window_and_live_rules_override_the_profile()
    {
        var windows = new FakeWindows();
        windows.Add(T.W("code", handle: 10));
        windows.Add(T.W("code", handle: 20));
        var desktops = new FakeVirtualDesktops("Desktop 1", "Arbeit", "Tests");
        var profile = new SessionSnapshot { Windows = { T.W("code", desktop: 1) } };
        var rules = new RuleEngine(new AppRule[]
        {
            new() { ProcessName = "code", TargetDesktop = 1 },
            new() { ProcessName = "code", TargetDesktop = 3, ApplyLive = true },
        });
        var distributor = new WindowDistributor(windows, desktops, rules);

        var report = distributor.Distribute(profile, new AppSettings(), CancellationToken.None, newWindow: 20);

        Assert.Equal(new[] { "move 20->2" }, desktops.Calls);
        Assert.Equal(DistributionStatus.Moved, Assert.Single(report.Items).Status);
    }

    [Fact]
    public void Preview_does_not_create_missing_desktops_and_application_does()
    {
        var windows = new FakeWindows();
        windows.Add(T.W("steam", handle: 42));
        var desktops = new FakeVirtualDesktops("Desktop 1");
        var profile = new SessionSnapshot
        {
            Windows = { T.W("steam", desktop: 1) },
            Desktops = { new DesktopInfo { Name = "Gaming", Index = 1 } },
        };
        var distributor = new WindowDistributor(windows, desktops, new RuleEngine(Array.Empty<AppRule>()));

        var preview = distributor.Distribute(profile, new AppSettings(), CancellationToken.None, preview: true);
        Assert.Equal(DistributionStatus.Planned, Assert.Single(preview.Items).Status);
        Assert.Empty(desktops.Calls);
        var applied = distributor.Distribute(profile, new AppSettings(), CancellationToken.None);
        Assert.Equal(DistributionStatus.Moved, Assert.Single(applied.Items).Status);
        Assert.Equal(new[] { "create Gaming", "move 42->1" }, desktops.Calls);
        var repeated = distributor.Distribute(profile, new AppSettings(), CancellationToken.None);
        Assert.Equal(DistributionStatus.AlreadyAssigned, Assert.Single(repeated.Items).Status);
        Assert.Equal(2, desktops.Calls.Count);
    }
}
