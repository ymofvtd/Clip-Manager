using System.Diagnostics;
using VideoTrayApp;

internal static class ArchiveMonthChecks
{
    internal static void Run(string parent, Action<string, uint, byte> write)
    {
        string root = Directory.CreateDirectory(Path.Combine(parent, "archive-months")).FullName;
        string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        string source = Folder("source"), second = Folder("second"), archive = Folder("archive"), data = Folder("data");
        var progress = new TestProgress();
        var ct = CancellationToken.None;
        var november = new DateTimeOffset(new DateTime(2026, 11, 30, 23, 59, 59, DateTimeKind.Local));
        var december = november.AddSeconds(1);
        string first = Path.Combine(source, "same.MP4"), next = Path.Combine(second, "same.MP4");
        MonthlyBatchChecks.WriteDated(first, 2, 101, november, write);
        MonthlyBatchChecks.WriteDated(next, 3, 102, december, write);
        string undated = Path.Combine(source, "undated.mp4");
        write(undated, 4, 103);
        foreach (string path in new[] { first, next, undated })
        {
            File.SetCreationTimeUtc(path, new DateTime(2020, 4, 15));
            File.SetLastWriteTimeUtc(path, new DateTime(2024, 2, 15));
        }
        var settings = new ArchiveSettings { Sources = [source, second], Destination = archive,
            Speed = ArchiveSpeed.Fast, SettlingSeconds = 0, PreserveOriginalName = true };
        ArchiveResult Run() => ClipArchiver.Run(settings, data, VideoFiles.CreateExtensions(), progress, ct);
        string nov = Path.Combine(archive, "2026-11", "same.MP4");
        string dec = Path.Combine(archive, "2026-12", "same.MP4");
        string unknown = Path.Combine(archive, "Unknown date", "undated.mp4");
        var result = Run();
        Check(result.Errors.Count == 0 && result.Copied == 3 && File.Exists(nov) && File.Exists(dec) && File.Exists(unknown)
            && Directory.GetDirectories(archive).Length == 3 && !Directory.EnumerateFiles(archive).Any(),
            "Embedded local midnight splits same-name clips across November and December, ignoring creation, modification and import dates");
        Check(Run().Unchanged == 3, "Metadata receipts protect copies in both monthly and undated folders");
        var shuffle = ClipBatchShuffler.Analyze(archive, TimeSpan.FromMinutes(1), VideoFiles.CreateExtensions(), progress, ct);
        Check(shuffle.Changes.Count == 3 && shuffle.Changes.All(c => Path.GetDirectoryName(c.Destination) == Path.Combine(archive, "batch_0001")),
            "Shuffle includes month and undated clips without reusing their folders for mixed output");

        // Recreate an old flat archive with a mixture of cataloged, unindexed and nested copies.
        string flat = Path.Combine(archive, "same.MP4"), loose = Path.Combine(archive, "legacy.mp4");
        File.Move(nov, flat); File.Move(dec, loose);
        File.Move(unknown, Path.Combine(archive, "unknown.mp4"));
        File.SetCreationTimeUtc(flat, new DateTime(2022, 2, 10));
        File.SetLastWriteTimeUtc(flat, new DateTime(2021, 3, 10));
        Directory.Delete(Path.GetDirectoryName(dec)!);
        Check(Run().Unchanged == 3 && File.Exists(flat) && !File.Exists(dec),
            "Normal runs recognize older loose copies without reorganizing or duplicating them");
        string indexPath = ArchiveIndex.IndexPath(data, archive);
        var before = ArchiveIndex.Load(indexPath, archive);
        var sourceReceipt = before.SourceReceipts[first];
        var origin = before.FindEntry(sourceReceipt.Identity)!.Sources.Single();
        string nested = Directory.CreateDirectory(Path.Combine(archive, "batch_0001")).FullName;
        File.Copy(first, Path.Combine(nested, "same.MP4"));
        string backup = Directory.CreateDirectory(Path.Combine(nested, "Backup")).FullName;
        File.Copy(next, Path.Combine(backup, "saved.mp4"));
        write(nov, 5, 104);
        byte[] occupied = File.ReadAllBytes(nov);
        var indexBytes = File.ReadAllBytes(indexPath);
        ArchiveMonthPlan Preview(bool recursive = false) => ArchiveMonthPlan.Analyze(archive, data, recursive, progress, ct);
        var plan = Preview();
        Check(plan.Moves.Count == 2 && plan.Errors.Count == 0 && plan.Undated.SequenceEqual([Path.Combine(archive, "unknown.mp4")])
            && !Directory.Exists(Path.GetDirectoryName(dec)) && File.ReadAllBytes(indexPath).SequenceEqual(indexBytes)
            && plan.Moves.Single(m => m.File.Path == flat).Target == Path.Combine(archive, "2026-11", "same__1.MP4"),
            "Read-only preview uses MP4 dates, leaves undated files and subfolders alone and reserves safe collision suffixes");
        plan = Preview(true);
        Check(plan.Moves.Count == 3 && plan.Moves.Select(m => m.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3
            && plan.Moves.All(m => m.File.Path != nov && !m.File.Path.StartsWith(backup)),
            "Optional nested organization retains duplicates and skips existing months and Backup trees");
        using (var cancel = new CancellationTokenSource())
        {
            bool cancelled = false;
            try { plan.Execute(new TestProgress { OnReport = i => { if (i == 1) cancel.Cancel(); } }, cancel.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && plan.Moves.All(m => File.Exists(m.File.Path) && !File.Exists(m.Target))
                && File.ReadAllBytes(indexPath).SequenceEqual(indexBytes), "Cancellation restores moved archive clips and leaves the catalog intact");
        }
        plan = Preview(true);
        string conflict = plan.Moves.First(m => m.Month == "2026-11").Target;
        File.WriteAllText(conflict, "external");
        bool refused = false;
        try { plan.Execute(progress, ct); } catch (IOException) { refused = true; }
        Check(refused && File.ReadAllText(conflict) == "external" && plan.Moves.All(m => File.Exists(m.File.Path)),
            "A newly occupied target rejects the whole reviewed plan before any moves");
        File.Delete(conflict);
        string unindexed = Path.Combine(nested, "same.MP4");
        MonthlyBatchChecks.WriteDated(unindexed, 2, 101, december, write);
        refused = false;
        try { plan.Execute(progress, ct); } catch (IOException) { refused = true; }
        Check(refused && plan.Moves.All(m => File.Exists(m.File.Path) && !File.Exists(m.Target)),
            "An edited recording timestamp invalidates the review without moving any earlier clips");
        File.Copy(first, unindexed, overwrite: true);
        plan = Preview(true);
        using (var blocked = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            refused = false;
            try { plan.Execute(progress, ct); } catch (IOException) { refused = true; }
            Check(refused && plan.Moves.All(m => File.Exists(m.File.Path) && !File.Exists(m.Target))
                && !Directory.Exists(Path.GetDirectoryName(dec)), "A failed catalog commit rolls back archive moves and new month folders");
        }
        plan = Preview(true);
        plan.Execute(progress, ct);
        var after = ArchiveIndex.Load(indexPath, archive);
        Check(plan.Moves.All(m => !File.Exists(m.File.Path) && File.Exists(m.Target)
                && after.FindEntry(after.LocationHints[m.Target].Identity)!.Locations.Contains(m.Target))
            && after.SourceReceipts[first] == sourceReceipt && after.FindEntry(sourceReceipt.Identity)!.Sources.Single() == origin
            && File.ReadAllBytes(nov).SequenceEqual(occupied) && File.Exists(first) && File.Exists(next)
            && File.Exists(Path.Combine(backup, "saved.mp4")) && File.Exists(plan.Undated.Single()),
            "Organization updates the catalog once, retaining origins, receipts, undated files, duplicates and source files");
        Check(Preview(true).Moves.Count == 0 && Run().Unchanged == 3,
            "Reorganizing is idempotent and later Archive runs reuse moved copies");

        string large = Folder("large");
        const int count = 5000;
        for (int i = 0; i < count; i++)
            MonthlyBatchChecks.WriteDated(Path.Combine(large, $"{i:D4}.mp4"), (uint)(i + 1), (byte)i, i % 2 == 0 ? november : december, write);
        var watch = Stopwatch.StartNew();
        var bulk = ArchiveMonthPlan.Analyze(large, data, false, progress, ct);
        bulk.Execute(progress, ct);
        var loaded = ArchiveIndex.Load(bulk.IndexPath, large);
        Check(bulk.Moves.Count == count && loaded.Entries.Count == count && !Directory.EnumerateFiles(large).Any()
            && Directory.GetFiles(Path.Combine(large, "2026-11")).Length == count / 2
            && Directory.GetFiles(Path.Combine(large, "2026-12")).Length == count / 2,
            "Organizing 5,000 generated MP4s publishes two month folders and a complete catalog");
        var limiter = new IoRateLimiter(null, new ArchiveClock());
        Check(!loaded.Refresh(VideoFiles.CreateExtensions(), limiter, [], ct) && limiter.BytesCharged == 0,
            "All 5,000 relocated file stamps remain usable after restarting without rehashing videos");
        Console.WriteLine($"MEASURE: 5,000 tiny MP4s previewed, moved, indexed and reconciled in {watch.Elapsed.TotalSeconds:F2}s.");
    }

    private static void Check(bool condition, string message)
    { if (!condition) throw new Exception("FAIL: " + message); Console.WriteLine("PASS: " + message); }
}
