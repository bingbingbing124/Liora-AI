using System;
using System.IO;
using System.Linq;
using System.Numerics;
using DesktopPet.MotionLab;
using Xunit;

namespace DesktopPet.Tests;

public sealed class MotionLabTests
{
    static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));

    [Fact]
    public void BatchScanKeepsGoodTakesWhenOneTakeIsBroken()
    {
        string dir = Path.Combine(Path.GetTempPath(), "liora-motion-" + Guid.NewGuid().ToString("N"));
        try
        {
            var lab = new Lab(dir, TargetRig.Load(Root));
            Fixtures.Create(Root, lab);
            var report = lab.Scan();
            Assert.Equal(6, report.Clips.Count);
            Assert.Equal(4, report.Clips.Count(c => c.Error == null));
            Assert.Contains(report.Clips, c => c.File == "Multi.glb" && c.Index == 1 && c.Error != null);
            Assert.Contains(report.Clips, c => c.File == "Multi.glb" && c.Index == 2 && c.Error == null);
            Assert.All(report.Clips.Where(c => c.Error == null), c => Assert.Equal("pending", c.Status));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void PreviewTimelineInterpolatesAndLoops()
    {
        var candidate = new Candidate(1, "target", 1, true, new()
        {
            ["head"] = [[0,0,0,1], [0,0,1,0]]
        });
        var timeline = new PreviewTimeline(candidate);
        var middle = timeline.Sample("head", .5f);
        Assert.InRange(Math.Abs(middle.Length() - 1), 0, .00001);
        Assert.Equal(timeline.Sample("head", 1.5f), timeline.Sample("head", .5f));
    }

    [Fact]
    public void ApprovalManifestContainsOnlyExplicitlyApprovedCandidate()
    {
        string dir = Path.Combine(Path.GetTempPath(), "liora-motion-" + Guid.NewGuid().ToString("N"));
        try
        {
            var lab = new Lab(dir, TargetRig.Load(Root));
            Fixtures.Create(Root, lab);
            var report = lab.Scan();
            var item = report.Clips.First(c => c.Error == null);
            lab.Mark(report, item.Id!, "approved");
            var approved = lab.Approved();
            Assert.Contains(approved.Clips, c => c.Id == item.Id && c.Status == "approved");
            Assert.DoesNotContain(approved.Clips, c => c.Error != null);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
