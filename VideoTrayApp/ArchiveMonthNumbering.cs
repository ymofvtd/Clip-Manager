using System.Collections.ObjectModel;
using System.Globalization;

namespace VideoTrayApp;

internal sealed partial record ArchiveMonthPlan
{
    // Keep the entire reviewed set, including unchanged and skipped MP4s. An arrival
    // between preview and confirmation could change every later number in its month.
    private ReadOnlyCollection<RenameFile>? NumberingInputs { get; init; }
    internal ReadOnlyCollection<string> OutsideMonth { get; private init; } = [];
    internal bool Numbering => NumberingInputs is not null;
    internal int RenameCount => Moves.Count(m => !m.Unchanged);
    private string NumberingSummary
    {
        get
        {
            if (Moves.Count == 0 && Undated.Count + OutsideMonth.Count == 0)
                return "No MP4s found directly inside YYYY-MM folders. Use Organize by month first for loose clips.";
            int count = RenameCount;
            string summary = $"{count:N0} to rename, {Moves.Count - count:N0} already numbered.";
            if (Undated.Count > 0) summary += $" {Undated.Count:N0} skipped without a creation date.";
            if (OutsideMonth.Count > 0) summary += $" {OutsideMonth.Count:N0} skipped outside their month.";
            return summary;
        }
    }

    internal static ArchiveMonthPlan AnalyzeNumbering(string destination, string dataFolder,
        IOperationProgress progress, CancellationToken ct)
    {
        ActionPreset.ValidateFolder(destination);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        string indexPath = ArchiveIndex.IndexPath(dataFolder, root);
        var index = ArchiveIndex.Load(indexPath, root);
        var inputs = new List<RenameFile>();
        var moves = new List<ArchiveMonthMove>();
        var undated = new List<string>();
        var outside = new List<string>();
        var limiter = new IoRateLimiter(null, new ArchiveClock());
        foreach (string folder in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            string month = Path.GetFileName(folder);
            if (!ArchivePaths.IsDatedMonth(month) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
            var dated = new List<ArchiveMonthMove>();
            foreach (string path in MonthFiles([folder], ct))
            {
                progress.SetIndeterminate($"Reading MP4 creation times — {month} • {inputs.Count + 1:N0}");
                var (file, cached, created) = ReadClip(path, index, limiter, ct);
                inputs.Add(file);
                if (created is null) { undated.Add(path); continue; }
                if (ArchivePaths.MonthName(created) != month) { outside.Add(path); continue; }
                dated.Add(new(file, path, cached, created.Value));
            }
            // MP4 times can tie to the second. Keep numeric names in numeric order so
            // a second run never puts 10 before 2 or shuffles an existing tie.
            int number = 0;
            foreach (var clip in dated.OrderBy(m => m.Embedded).ThenBy(m => ExistingNumber(m.File.Path))
                         .ThenBy(m => m.File.Path, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                string name = (++number).ToString(CultureInfo.InvariantCulture) + Path.GetExtension(clip.File.Path);
                moves.Add(clip with { Target = Path.Combine(folder, name) });
            }
        }
        return new(root, indexPath, moves.AsReadOnly(), undated.AsReadOnly(), [])
            { NumberingInputs = inputs.AsReadOnly(), OutsideMonth = outside.AsReadOnly() };
    }

    private static int ExistingNumber(string path) =>
        int.TryParse(Path.GetFileNameWithoutExtension(path), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            && n > 0 ? n : int.MaxValue;

    private static string[] MonthFiles(IEnumerable<string> folders, CancellationToken ct)
    {
        var errors = new List<string>();
        var files = ArchivePaths.Videos(folders, VideoFiles.CreateExtensions(), errors, ct, recursive: false).ToArray();
        if (errors.Count > 0) throw new IOException("Could not scan the complete month." + ClipIdentifier.FormatErrors(errors));
        return files;
    }

    internal ArchiveMonthPlan ForMonth(string month)
    {
        bool InMonth(string path) => Path.GetFileName(Path.GetDirectoryName(path)) == month;
        return this with
        {
            NumberingInputs = NumberingInputs!.Where(f => InMonth(f.Path)).ToList().AsReadOnly(),
            Moves = Moves.Where(m => m.Month == month).ToList().AsReadOnly(),
            Undated = Undated.Where(InMonth).ToList().AsReadOnly(),
            OutsideMonth = OutsideMonth.Where(InMonth).ToList().AsReadOnly()
        };
    }

    private void ValidateNumberingInputs(CancellationToken ct)
    {
        var inputs = NumberingInputs!;
        ValidateMonthContents(inputs.Select(f => f.Path), ct);
        foreach (var file in inputs) file.Verify(ct);
    }

    private void ValidateNumberedPaths(CancellationToken ct) =>
        ValidateMonthContents(Moves.Select(m => m.Target).Concat(Undated).Concat(OutsideMonth), ct);

    private static void ValidateMonthContents(IEnumerable<string> expected, CancellationToken ct)
    {
        var paths = expected.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folders = paths.Select(p => Path.GetDirectoryName(p)!).Distinct(StringComparer.OrdinalIgnoreCase);
        if (!paths.SetEquals(MonthFiles(folders, ct)))
            throw new IOException("The clips in a reviewed month changed. Preview the numbering again.");
    }

    // Only vacate numeric names that another reviewed clip will need. The same
    // transaction owns both steps, including swaps and the final catalog save.
    private static void StageOccupiedNumbers(ArchiveMonthMove[] changes, IoRateLimiter limiter, CancellationToken ct)
    {
        var targets = changes.Select(m => m.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < changes.Length; i++)
        {
            var move = changes[i];
            if (!targets.Contains(move.File.Path)) continue;
            ct.ThrowIfCancellationRequested();
            using var content = new ArchiveContent(move.File.Path, limiter, ct, allowRename: true);
            move.File.Verify(ct);
            string temporary = Path.Combine(Path.GetDirectoryName(move.File.Path)!, Guid.NewGuid().ToString("N") + ".pending");
            OperationTransaction.Move(move.File.Path, temporary);
            var staged = RenameFile.Read(temporary, ct);
            if (staged.Physical != move.File.Physical) throw new IOException("Clip replaced during numbering: " + move.File.Path);
            changes[i] = move with { File = staged };
        }
    }
}
