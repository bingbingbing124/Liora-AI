using System;
using System.IO;
using System.Linq;
using DesktopPet.MotionLab;

try
{
    var root = Directory.GetCurrentDirectory();
    var lab = new Lab(Path.Combine(root, ".motion-lab"), TargetRig.Load(root));
    if (args is ["demo"]) Fixtures.Create(root, lab);
    if (args is ["scan"] or ["demo"])
    {
        var report = lab.Scan();
        foreach (var row in report.Clips)
            Console.WriteLine($"{row.Id} {row.File} #{row.Index} {row.Name}  {row.Seconds:F3}s {row.Fps:F2}Hz  {row.Status} {row.Error}");
        Console.WriteLine($"成功 {report.Clips.Count(c => c.Error == null)} / {report.Clips.Count}  详见 .motion-lab/report.json");
        return report.Clips.Any(c => c.Error != null) ? 2 : 0;
    }
    if (args is ["mark", var id, var status])
    {
        lab.Mark(lab.Open(), id, status);
        Console.WriteLine($"{id} {status}");
        return 0;
    }
    Console.Error.WriteLine("demo | scan | mark <id> pending|repair|reject|approved");
    return 1;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
