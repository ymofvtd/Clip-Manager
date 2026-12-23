using System.Collections.ObjectModel;

namespace VideoTrayApp;

internal sealed record ArchiveMonthMove(RenameFile File, string Target, ClipIdentity? CachedIdentity, DateTimeOffset Embedded)
{
    internal string Month => Path.GetFileName(Path.GetDirectoryName(Target))!;
    internal bool Unchanged => string.Equals(File.Path, Target, StringComparison.OrdinalIgnoreCase);
    internal ContextRow ReviewRow(bool numbering) => new(File.Path, Month, Unchanged ? "Keep" : numbering ? "Rename" : "Move", File.Path, Target,
        Embedded.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
        "", WorkflowWorkspace.FormatSize(File.Length), Bytes: File.Length,
        Created: Embedded);
}

internal sealed partial record ArchiveMonthPlan(string Root, string IndexPath, ReadOnlyCollection<ArchiveMonthMove> Moves,
    ReadOnlyCollection<string> Undated, ReadOnlyCollection<string> Errors)
{
    private string MoveCount
    {
        get
        {
            int months = Moves.Select(m => m.Month).Distinct().Count();
            return $"{Moves.Count:N0} {(Moves.Count == 1 ? "clip" : "clips")} in {months:N0} {(months == 1 ? "month" : "months")}";
        }
    }
    internal string Summary => Numbering ? NumberingSummary : $"{MoveCount}. {Undated.Count:N0} without an embedded MP4 creation date will stay in place. "
        + $"{Errors.Count:N0} skipped due to errors.";

    private static (RenameFile File, ClipIdentity? Cached, DateTimeOffset? Created) ReadClip(
        string path, ArchiveIndex index, IoRateLimiter limiter, CancellationToken ct)
    {
        using var content = new ArchiveContent(path, limiter, ct);
        var file = RenameFile.Read(path, ct);
        var cached = index.CachedIdentity(path, file.Stamp);
        var created = cached is null ? null : index.FindEntry(cached)?.EmbeddedCreatedUtc;
        return (file, cached, created ?? content.CreationTime(ct));
    }

    internal static ArchiveMonthPlan Analyze(string destination, string dataFolder, bool includeSubfolders,
        IOperationProgress progress, CancellationToken ct)
    {
        ActionPreset.ValidateFolder(destination);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        string indexPath = ArchiveIndex.IndexPath(dataFolder, root);
        var index = ArchiveIndex.Load(indexPath, root);
        var errors = new List<string>();
        var undated = new List<string>();
        var moves = new List<ArchiveMonthMove>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var limiter = new IoRateLimiter(null, new ArchiveClock());
        progress.SetIndeterminate("Finding archived clips outside month folders…");
        var paths = ArchivePaths.Videos([root], VideoFiles.CreateExtensions(), errors, ct, recursive: includeSubfolders,
            includeSubfolder: path => !ArchivePaths.IsMonthName(Path.GetFileName(path))
                && !Path.GetFileName(path).Equals("Backup", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        for (int i = 0; i < paths.Length; i++)
        {
            string path = paths[i];
            progress.Report(i, paths.Length, $"Checking clip dates {i + 1:N0}/{paths.Length:N0} — {Path.GetFileName(path)}");
            ct.ThrowIfCancellationRequested();
            try
            {
                var (file, cached, created) = ReadClip(path, index, limiter, ct);
                if (created is not { } embedded)
                {
                    undated.Add(path);
                    continue;
                }
                string folder = ArchivePaths.MonthFolder(root, embedded);
                string target = Path.Combine(folder, Path.GetFileName(path));
                for (int suffix = 1; File.Exists(target) || Directory.Exists(target) || !reserved.Add(target); suffix++)
                {
                    ct.ThrowIfCancellationRequested();
                    target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(path)}__{suffix}{Path.GetExtension(path)}");
                }
                moves.Add(new(file, target, cached, embedded));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { errors.Add(path + ": " + ex.Message); }
        }
        ct.ThrowIfCancellationRequested();
        return new(root, indexPath, moves.AsReadOnly(), undated.AsReadOnly(), errors.AsReadOnly());
    }

    internal string Execute(IOperationProgress progress, CancellationToken ct)
    {
        if (Moves.Count == 0) return Numbering ? NumberingSummary : "No clips to organize.";
        ActionPreset.ValidateFolder(Root);
        var index = ArchiveIndex.Load(IndexPath, Root);
        progress.SetIndeterminate("Checking reviewed archive paths…");
        if (Numbering) ValidateNumberingInputs(ct);
        var changes = Moves.Where(m => !m.Unchanged).ToArray();
        if (changes.Length == 0) return NumberingSummary;
        var originals = changes.Select(m => m.File.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var move in changes)
        {
            if (!Numbering) move.File.Verify(ct);
            ArchivePaths.RejectLinks(move.Target);
            if (Directory.Exists(move.Target) || File.Exists(move.Target) && !originals.Contains(move.Target))
                throw new IOException("Reviewed destination is now occupied. Review again: " + move.Target);
            changedPaths.Add(move.File.Path);
            changedPaths.Add(move.Target);
        }
        // Remove stale paths in a single pass, preserving all provenance and source receipts.
        index.RemoveLocations(changedPaths);
        string result = Numbering ? $"Renamed {changes.Length:N0} by MP4 creation time. {Moves.Count - changes.Length:N0} already numbered. "
            + $"{Undated.Count + OutsideMonth.Count:N0} skipped.\n{Root}"
            : $"Organized {MoveCount}. {Undated.Count:N0} left in place without a date. {Errors.Count:N0} skipped due to errors.\n{Root}";
        var limiter = new IoRateLimiter(null, new ArchiveClock());
        // The atomic index save is the commit point. A later cancellation must not undo indexed moves.
        return PlanExecution.Transaction(progress, CancellationToken.None, () =>
        {
            if (Numbering) StageOccupiedNumbers(changes, limiter, ct);
            int done = 0;
            foreach (var move in changes)
            {
                progress.Report(done, changes.Length, $"{(Numbering ? "Renaming" : "Moving")} {done + 1:N0}/{changes.Length:N0} — {move.Month}");
                ct.ThrowIfCancellationRequested();
                string folder = Path.GetDirectoryName(move.Target)!;
                ArchivePaths.RejectLinks(folder);
                if (!Numbering) OperationTransaction.CreateDirectory(folder);
                ActionPreset.ValidateFolder(folder);
                using var content = new ArchiveContent(move.File.Path, limiter, ct, move.Target, allowRename: true);
                move.File.Verify(ct);
                // Preview only reads metadata. Hash uncataloged files once, on the protected handle used for the move.
                if (move.File.Stamp is null && content.CreationTime(ct) != move.Embedded)
                    throw new IOException("Clip creation date changed after review: " + move.File.Path);
                var identity = move.CachedIdentity ?? content.Identity(ct, (bytes, total) =>
                    progress.Report(done, changes.Length, $"Indexing {Path.GetFileName(move.Target)} — {bytes:N0}/{total:N0} bytes"));
                ct.ThrowIfCancellationRequested();
                if (move.CachedIdentity is null)
                {
                    move.File.Verify(ct);
                    ActionPreset.ValidateFolder(folder);
                }
                OperationTransaction.Move(move.File.Path, move.Target);
                if (PhysicalFile.Read(move.Target) != move.File.Physical)
                    throw new IOException("Clip was replaced during the move: " + move.Target);
                index.RecordLocation(identity, move.Target, content.Stamp, move.Embedded);
                done++;
            }
            progress.Report(done, changes.Length, "Saving the updated archive catalog…");
            if (Numbering) ValidateNumberedPaths(ct);
            ct.ThrowIfCancellationRequested();
            index.Save(IndexPath);
            return result;
        });
    }
}
