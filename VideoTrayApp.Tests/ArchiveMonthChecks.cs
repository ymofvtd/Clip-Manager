using System.Diagnostics;
using VideoTrayApp;

internal static class ArchiveMonthChecks
{
    internal static void Run(string parent, Action<string, uint, byte> write)
    {
        Numbering(parent, write);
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
        var numbers = ArchiveMonthPlan.AnalyzeNumbering(large, data, progress, ct);
        numbers.Execute(progress, ct);
        Check(numbers.Moves.Count == count && numbers.Moves.All(m => m.CachedIdentity is not null && File.Exists(m.Target))
            && ArchiveMonthPlan.AnalyzeNumbering(large, data, progress, ct).RenameCount == 0,
            "All 5,000 clips with tied timestamps stay numbered in the same order on a second preview");
    }

    internal static void Numbering(string parent, Action<string, uint, byte> write)
    {
        string root = Directory.CreateDirectory(Path.Combine(parent, "month-numbering")).FullName;
        string source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        string archive = Directory.CreateDirectory(Path.Combine(root, "archive")).FullName;
        string data = Path.Combine(root, "data");
        var progress = new TestProgress();
        var ct = CancellationToken.None;
        var november = new DateTimeOffset(2026, 11, 10, 15, 0, 0, TimeSpan.Zero);
        var december = november.AddMonths(1);
        string Dated(string folder, string name, DateTimeOffset created, byte id)
        {
            string path = Path.Combine(folder, name);
            MonthlyBatchChecks.WriteDated(path, 2, id, created, write);
            return path;
        }
        string early = Dated(source, "z.mp4", november, 10);
        string late = Dated(source, "a.mp4", november.AddSeconds(1), 11);
        File.SetCreationTimeUtc(early, new DateTime(2028, 1, 1));
        File.SetLastWriteTimeUtc(early, new DateTime(2028, 1, 1));
        File.SetCreationTimeUtc(late, new DateTime(2021, 1, 1));
        File.SetLastWriteTimeUtc(late, new DateTime(2021, 1, 1));
        var settings = new ArchiveSettings { Sources = [source], Destination = archive, Speed = ArchiveSpeed.Fast, SettlingSeconds = 0 };
        ArchiveResult Run() => ClipArchiver.Run(settings, data, VideoFiles.CreateExtensions(), progress, ct);
        Check(Run().Copied == 2, "Numbering fixture starts with two verified hash-named copies");
        string nov = Path.Combine(archive, "2026-11");
        string dec = Directory.CreateDirectory(Path.Combine(archive, "2026-12")).FullName;
        string decEarly = Dated(dec, "2.MP4", december.AddMinutes(-1), 12);
        string decLate = Dated(dec, "1.mp4", december, 13);
        byte[] firstBytes = File.ReadAllBytes(decEarly), lastBytes = File.ReadAllBytes(decLate);
        string undated = Path.Combine(nov, "unknown.mp4");
        write(undated, 2, 14);
        string outside = Dated(nov, "wrong-month.mp4", december, 15);
        string loose = Dated(archive, "loose.mp4", november, 16);
        string batch = Dated(Directory.CreateDirectory(Path.Combine(archive, "batch_0001")).FullName, "clip.mp4", november, 17);
        string nested = Dated(Directory.CreateDirectory(Path.Combine(nov, "nested")).FullName, "clip.mp4", november, 18);
        ArchiveMonthPlan Preview() => ArchiveMonthPlan.AnalyzeNumbering(archive, data, progress, ct);
        var all = Preview();
        string first = Path.Combine(nov, "1.mp4"), second = Path.Combine(nov, "2.mp4");
        Check(all.Moves.Count == 4 && all.RenameCount == 4 && all.Undated.SequenceEqual([undated])
            && all.OutsideMonth.SequenceEqual([outside]) && all.Moves.All(m => File.Exists(m.File.Path))
            && !File.Exists(first) && all.Moves.Select(m => Path.GetFileName(m.Target)).SequenceEqual(["1.mp4", "2.mp4", "1.MP4", "2.mp4"]),
            "Read-only numbering preview restarts at 1 per month and preserves extensions, excluding undated and misplaced clips");
        void Refuse(ArchiveMonthPlan plan, string message)
        {
            bool failed = false;
            try { plan.Execute(progress, ct); } catch (IOException) { failed = true; }
            Check(failed && plan.Moves.All(m => File.Exists(m.File.Path)), message);
        }
        string arrival = Dated(nov, "new.mp4", november.AddDays(-1), 19);
        Refuse(all, "An earlier arrival after preview invalidates numbering before changes");
        File.Delete(arrival);
        Directory.CreateDirectory(first);
        Refuse(all, "An occupied numeric destination cannot cause overwrite or a gap");
        Directory.Delete(first);
        all.ForMonth("2026-11").Execute(progress, ct);
        Check(File.ReadAllBytes(first).SequenceEqual(File.ReadAllBytes(early)) && File.ReadAllBytes(second).SequenceEqual(File.ReadAllBytes(late))
            && File.ReadAllBytes(decEarly).SequenceEqual(firstBytes) && File.ReadAllBytes(decLate).SequenceEqual(lastBytes)
            && new[] { undated, outside, batch, nested, loose }.All(File.Exists),
            "Single-month numbering uses exact embedded creation time and leaves other folders and excluded files untouched");
        var index = ArchiveIndex.Load(all.IndexPath, archive);
        Check(index.FindEntry(index.SourceReceipts[early].Identity)!.Locations.Single() == first
            && index.FindEntry(index.SourceReceipts[late].Identity)!.Locations.Single() == second && Run().Unchanged == 2,
            "Archive receipts, original source provenance and deduplication survive numbering");
        var swap = Preview().ForMonth("2026-12");
        byte[] indexBefore = File.ReadAllBytes(swap.IndexPath);
        using (var cancel = new CancellationTokenSource())
        {
            bool cancelled = false;
            try { swap.Execute(new TestProgress { OnReport = i => { if (i == 1) cancel.Cancel(); } }, cancel.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && File.ReadAllBytes(decEarly).SequenceEqual(firstBytes) && File.ReadAllBytes(decLate).SequenceEqual(lastBytes)
                && !Directory.EnumerateFiles(dec, "*.pending").Any() && indexBefore.SequenceEqual(File.ReadAllBytes(swap.IndexPath)),
                "Cancelling a numeric swap restores both files and leaves the catalog unchanged");
        }
        using (var blocked = new FileStream(swap.IndexPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Refuse(Preview().ForMonth("2026-12"), "A catalog save failure rolls back completed numeric swaps");
        Preview().Execute(progress, ct);
        Check(File.ReadAllBytes(Path.Combine(dec, "1.MP4")).SequenceEqual(firstBytes)
            && File.ReadAllBytes(Path.Combine(dec, "2.mp4")).SequenceEqual(lastBytes) && Preview().RenameCount == 0,
            "Numbering safely swaps existing numeric names and a repeat run changes nothing");
        string earlier = Dated(source, "backfill.mp4", november.AddDays(-1), 20);
        Check(Run().Copied == 1, "Earlier recordings still archive under the configured naming mode");
        Preview().Execute(progress, ct);
        Check(File.ReadAllBytes(first).SequenceEqual(File.ReadAllBytes(earlier)) && File.ReadAllBytes(second).SequenceEqual(File.ReadAllBytes(early))
            && File.ReadAllBytes(Path.Combine(nov, "3.mp4")).SequenceEqual(File.ReadAllBytes(late)) && Run().Unchanged == 3,
            "Renumbering after backfill inserts the earlier recording at 1 and shifts later recordings without gaps");
    }

    private static void Check(bool condition, string message)
    { if (!condition) throw new Exception("FAIL: " + message); Console.WriteLine("PASS: " + message); }
}
