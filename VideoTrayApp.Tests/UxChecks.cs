using System.Reflection;
using System.Diagnostics;
using System.Security.Cryptography;
using VideoTrayApp;

internal static class UxChecks
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr handle, IntPtr device, uint flags);
    internal static void Run(string parent, Action<string, uint, byte> write)
    {
        string source = Directory.CreateDirectory(Path.Combine(parent, "ux-source")).FullName;
        string data = Directory.CreateDirectory(Path.Combine(parent, "ux-data")).FullName;
        string destination = Directory.CreateDirectory(Path.Combine(parent, "ux-destination")).FullName;
        var progress = new TestProgress();
        write(Path.Combine(source, "original-a.mp4"), 2, 10); write(Path.Combine(source, "original-b.mp4"), 3, 20);
        var original = Snapshot(source);
        string scannedPath = Path.Combine(source, "original-a.mp4");
        var scannedIdentity = ClipIdentifier.ReadIdentity(scannedPath, CancellationToken.None);
        string matchingReplacement = scannedPath + ".replacement"; File.Copy(scannedPath, matchingReplacement);
        var scannedGuard = PlannedFile.ReadExpected(scannedPath, scannedIdentity, CancellationToken.None);
        File.Move(scannedPath, scannedPath + ".original"); File.Move(matchingReplacement, scannedPath);
        bool replaced = false;
        try { scannedGuard.Verify(CancellationToken.None); } catch (IOException) { replaced = true; }
        Check(replaced, "A physically replaced file invalidates review even when its full content is identical");
        File.Delete(scannedPath); File.Move(scannedPath + ".original", scannedPath);
        File.AppendAllText(scannedPath, "changed after scan"); bool contentChanged = false;
        try { PlannedFile.ReadExpected(scannedPath, scannedIdentity, CancellationToken.None); } catch (IOException) { contentChanged = true; }
        Check(contentChanged, "Content changed between exact scan and preview cannot become a newly authorized cleanup or identify target");
        write(scannedPath, 2, 10); original = Snapshot(source);
        var rename = RenamePlan.Analyze(source, PresetAction.ShuffleAndName, 100, 4, "clip_", 12, MainShell.VideoExtensions, progress, CancellationToken.None, new Random(42));
        Check(original.SequenceEqual(Snapshot(source)), "Rename analysis is mutation-free");
        var reviewedHashes = rename.Changes.ToDictionary(c => c.File.Path, c => Hash(c.File.Path));
        rename.Execute(progress, CancellationToken.None);
        Check(rename.Changes.All(c => File.Exists(c.Destination) && Hash(c.Destination) == reviewedHashes[c.File.Path]), "Rename execution uses the exact reviewed random mapping");
        var changed = RenamePlan.Analyze(source, PresetAction.NameByTens, 0, 0, "", 12, MainShell.VideoExtensions, progress, CancellationToken.None);
        File.AppendAllText(changed.Changes[0].File.Path, "changed");
        original = Snapshot(source); bool rejected = false;
        try { changed.Execute(progress, CancellationToken.None); } catch (IOException) { rejected = true; }
        Check(rejected && original.SequenceEqual(Snapshot(source)), "Changed files invalidate a rename review before any mutation");
        var retry = RenamePlan.Analyze(source, PresetAction.ShuffleRandom, 0, 0, "", 12, MainShell.VideoExtensions, progress, CancellationToken.None, new Random(8));
        original = Snapshot(source); using (var cancellation = new CancellationTokenSource())
        {
            bool cancelled = false;
            try { retry.Execute(new TestProgress { OnMessage = message => { if (message.StartsWith("Renaming reviewed files")) cancellation.Cancel(); } }, cancellation.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && original.SequenceEqual(Snapshot(source)), "Cancelling a staged rename restores every original path and byte");
        }
        string batches = Directory.CreateDirectory(Path.Combine(parent, "ux-batches")).FullName;
        for (int i = 0; i < 5; i++) write(Path.Combine(batches, $"clip-{i}.mp4"), (uint)(i + 1), (byte)(30 + i));
        original = Snapshot(batches);
        var shuffle = ClipBatchShuffler.Analyze(batches, TimeSpan.FromSeconds(5), MainShell.VideoExtensions, progress, CancellationToken.None, new Random(11));
        Check(original.SequenceEqual(Snapshot(batches)) && Directory.GetDirectories(batches).Length == 0, "Shuffle Batches analysis neither moves clips nor creates folders");
        ClipBatchShuffler.Execute(shuffle, progress, CancellationToken.None);
        Check(shuffle.Changes.All(c => File.Exists(c.Destination)), "Shuffle Batches executes the exact reviewed folders and filenames");
        string prepareSource = Directory.CreateDirectory(Path.Combine(parent, "ux-prepare-source")).FullName;
        write(Path.Combine(prepareSource, "unnumbered.mp4"), 3, 44); write(Path.Combine(prepareSource, "2.mp4"), 4, 45);
        string starter = Directory.CreateDirectory(Path.Combine(destination, "c_10")).FullName;
        write(Path.Combine(starter, "starter.mp4"), 2, 44); // different duration/content: keep it
        var draft = new ActionPreset { Action = PresetAction.PrepareBatch, Target = prepareSource, UseWorkingFolder = false, Destination = destination, Selection = BatchSelection.AllVideos, DurationMinutes = 1 };
        original = Snapshot(prepareSource);
        var prepare = PrepareBatchPlan.Analyze(draft, prepareSource, MainShell.VideoExtensions, progress, CancellationToken.None, new Random(4));
        Check(original.SequenceEqual(Snapshot(prepareSource)) && !Directory.Exists(Path.Combine(prepareSource, "Backup")) && prepare.Batch.Path == starter,
            "Prepare Batch analysis resolves the starter folder without making backups or moving files");
        string arrival = Path.Combine(starter, "new-arrival.mp4"); write(arrival, 1, 46);
        original = Snapshot(prepareSource); rejected = false;
        try { prepare.Execute(progress, CancellationToken.None); } catch (IOException) { rejected = true; }
        Check(rejected && original.SequenceEqual(Snapshot(prepareSource)), "A new starter video invalidates the reviewed batch before recycling or moving files");
        File.Delete(arrival);
        prepare.Execute(progress, CancellationToken.None);
        Check(prepare.Changes.All(c => File.Exists(c.Destination)) && !Directory.Exists(Path.Combine(prepareSource, "Backup"))
            && File.Exists(Path.Combine(starter, "starter.mp4")),
            "Prepare Batch executes reviewed moves without backups while preserving starter filenames");
        var offline = new ActionPreset { Target = @"Z:\unavailable", UseWorkingFolder = false, Action = PresetAction.ShuffleRandom };
        offline.ValidateForSave();
        Check(offline.Target == @"Z:\unavailable", "Preset editing accepts an unavailable absolute path without changing execution-time validation");
        string malformedPresetPath = Path.Combine(data, "invalid-presets.json");
        const string malformedPreset = "{\"Presets\":[{\"Id\":\"example\",\"Target\":null}],\"Defaults\":{}}";
        File.WriteAllText(malformedPresetPath, malformedPreset); rejected = false;
        try { PresetStore.Load(malformedPresetPath); } catch (InvalidDataException) { rejected = true; }
        Check(rejected && File.ReadAllText(malformedPresetPath) == malformedPreset, "Malformed preset fields report an error and preserve the original settings for repair");
        Updater(parent);
        TransactionOwnership(parent);
        File.WriteAllText(Path.Combine(data, "ui_settings.json"), "{invalid");
        var prefs = UiPreferences.Load(data, out string warning);
        Check(warning.Length > 0 && File.ReadAllText(Path.Combine(data, "ui_settings.json")) == "{invalid", "Corrupt UI settings use defaults while retaining the original for recovery");
        prefs.Bounds = new Rectangle(-9000, -9000, 9000, 9000); prefs.Theme = AppTheme.Dark;
        prefs.RecentPaths = [@"Z:\temporarily-offline"]; prefs.Save(data);
        var loaded = UiPreferences.Load(data, out warning);
        Check(loaded.Theme == AppTheme.Dark && loaded.RecentPaths.SequenceEqual(prefs.RecentPaths), "New UI preferences preserve unavailable paths and round-trip independently");
        Check(Directory.GetFiles(data, "ui_settings.json.corrupt-*.json").Any(path => File.ReadAllText(path) == "{invalid"), "Saving default UI preferences backs up the original corrupt content");
        string schemaFolder = Directory.CreateDirectory(Path.Combine(data, "unsupported-schema")).FullName;
        File.WriteAllText(Path.Combine(schemaFolder, "ui_settings.json"), "{\"SchemaVersion\":99}");
        UiPreferences.Load(schemaFolder, out warning);
        Check(warning.Length > 0 && File.ReadAllText(Path.Combine(schemaFolder, "ui_settings.json")).Contains("99"), "Unsupported preference versions show a warning and retain the original instead of blocking startup");
        File.WriteAllText(Path.Combine(schemaFolder, "activity.json"), "{\"SchemaVersion\":99,\"Entries\":[]}");
        var unsupportedHistory = new ActivityHistory(schemaFolder);
        Check(unsupportedHistory.Warning.Length > 0 && unsupportedHistory.Entries.Count == 0, "Unsupported activity schemas retain the original and show an empty usable history with a warning");
        Check(new Rectangle(0, 0, 900, 600).Contains(UiPreferences.ClampBounds(prefs.Bounds, new Rectangle(0, 0, 900, 600))), "Restored window geometry clamps to a connected work area");
        var history = new ActivityHistory(data);
        for (int i = 0; i < 140; i++) history.Add(new("test", "scope", DateTimeOffset.Now, null, JobState.Running, "in progress"));
        history.Save(data); var restored = new ActivityHistory(data);
        Check(restored.Entries.Count == 100 && restored.Entries.All(e => e.State == JobState.Interrupted), "Activity remains bounded and interrupted work never restores as success");
        Ui(prefs, data, source, write);
    }

    private static void Ui(UiPreferences prefs, string data, string source, Action<string, uint, byte> write)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Control.CheckForIllegalCrossThreadCalls = true;
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                string images = Path.GetFullPath("docs/ux/screenshots"); Directory.CreateDirectory(images);
                WatchFolderSettings.Save(data, []);
                using (var old = new Form1(data, false)) { old.Show(); Application.DoEvents(); old.Hide(); }
                string trackedFolder = Directory.CreateDirectory(Path.Combine(data, "duration-library")).FullName;
                foreach (string clip in Directory.EnumerateFiles(source, "*.mp4")) File.Copy(clip, Path.Combine(trackedFolder, Path.GetFileName(clip)));
                WatchFolderSettings.Save(data, [trackedFolder, Path.Combine(data, "unavailable-tracking")]);
                string archiveDestination = Directory.CreateDirectory(Path.Combine(data, "continuous-archive")).FullName;
                new ArchiveSettings { Sources = [source], Destination = archiveDestination, Speed = ArchiveSpeed.Fast,
                    WatchContinuously = true, SettlingSeconds = 0 }.Save(data);
                prefs.Bounds = new Rectangle(50, 50, 1180, 760); prefs.Theme = AppTheme.Light; prefs.Save(data);
                File.WriteAllText(Path.Combine(data, "working_folder.txt"), source);
                var timer = Stopwatch.StartNew();
                using var shell = new MainShell(data); shell.Show(); Application.DoEvents();
                Console.WriteLine($"MEASURE: redesigned shell first screen {timer.ElapsedMilliseconds} ms; private memory {Process.GetCurrentProcess().PrivateMemorySize64 / 1_000_000d:0.0} MB.");
                Check(shell.Visible && shell.WindowState != FormWindowState.Minimized, "First launch opens visibly without modal setup or startup registration");
                var watcherTimeout = Stopwatch.StartNew();
                while (shell.Archive.Status.Copied < 2)
                {
                    if (watcherTimeout.ElapsedMilliseconds > 10000) throw new Exception("New shell watch resumption timed out.");
                    Application.DoEvents(); Thread.Sleep(5);
                }
                Check(shell.Archive.Running && shell.Archives.Routes[0].Configuration.Settings.WatchContinuously, "New shell resumes saved watching without changing Archive enablement or source roots");
                typeof(MainShell).GetMethod("RefreshPresentation", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shell, []);
                var archiveButton = Descendants(shell).OfType<DesktopButton>().Single(b => Equals(b.Tag, "Archive"));
                Check(archiveButton.Text == "Archive" && archiveButton.StatusActive && archiveButton.StatusText.Contains("pending")
                    && archiveButton.AccessibleDescription!.Contains(archiveButton.StatusText)
                    && !Descendants(shell).OfType<Button>().Any(b => b.Text == "View activity"),
                    "Archive navigation exposes live active status accessibly and the redundant activity button is removed");
                var quickStats = Descendants(shell).Single(c => c.AccessibleName == "Duration quick stats");
                var settingsButton = Descendants(shell).OfType<DesktopButton>().Single(b => Equals(b.Tag, "Settings"));
                Check(quickStats.Parent == settingsButton.Parent && quickStats.Top >= settingsButton.Bottom
                    && quickStats.Controls.OfType<Label>().Count(l => l.AccessibleName?.StartsWith("Tracked duration:") == true) == 2,
                    "Duration quick stats show saved roots directly below Settings");
                shell.Navigate("Archive"); shell.Archive.Pause(); Capture(shell, Path.Combine(images, "archive-paused.png"));
                Check(!archiveButton.StatusActive && archiveButton.StatusText.StartsWith("Paused"), "Paused Archive loses the active dot and keeps its visible status");
                Check(shell.Archive.Status.Paused && shell.Archives.Routes[0].Configuration.Settings.WatchContinuously, "Pausing the new shell Archive retains continuous watch enablement");
                shell.Archive.Resume();
                foreach (string page in new[] { "Overview", "Archive", "Batches", "Find & clean", "Rename & shuffle", "Activity", "Settings" })
                {
                    timer.Restart(); shell.Navigate(page); Application.DoEvents();
                    Console.WriteLine($"MEASURE: navigate {page}: {timer.ElapsedMilliseconds} ms.");
                    Capture(shell, Path.Combine(images, page.Replace(" & ", "-").Replace(" ", "-").ToLowerInvariant() + "-light.png"));
                }
                foreach (var action in Enum.GetValues<PresetAction>().Where(a => a != PresetAction.Archive)) shell.OpenTool(action);
                Check(Enum.GetValues<PresetAction>().All(a => a == PresetAction.Archive || Descendants(shell).OfType<WorkflowWorkspace>().Any(w => w.Action == a)), "All nine actions remain reachable through integrated workspaces");
                string vodFolder = Directory.CreateDirectory(Path.Combine(data, "vod-workspace")).FullName;
                string clipLibrary = Directory.CreateDirectory(Path.Combine(vodFolder, "Clip Library")).FullName;
                File.WriteAllText(Path.Combine(clipLibrary, "Open Clip Library.cmd"), "");
                shell.Navigate("Find & clean");
                var find = Descendants(shell).OfType<ToolGroupWorkspace>().Single(group => group.AccessibleName == "Find & clean tools");
                find.Select("VodWorkspace");
                var vod = (VodWorkspace)find.Workspace("VodWorkspace")!;
                Descendants(vod).OfType<PathPicker>().Single().Value = vodFolder;
                Descendants(vod).OfType<Button>().Single(button => button.Text == "Transcribe VODs").PerformClick();
                Application.DoEvents();
                var transcription = (TranscriptionWorkspace)find.Workspace("TranscribeClips")!;
                Check(transcription.Visible && Descendants(transcription).OfType<PathPicker>().Any(picker => picker.Visible && picker.Value == vodFolder)
                    && UiPreferences.Load(data, out _).VodWorkspaceFolder == vodFolder,
                    "VOD workspace opens transcription on the selected folder and remembers it");
                string comparison = Directory.CreateDirectory(Path.Combine(data, "comparison")).FullName;
                string reference = Directory.GetFiles(source, "*.mp4")[0];
                File.Copy(reference, Path.Combine(comparison, "other-copy.mp4"));
                File.Copy(reference, Path.Combine(source, "duplicate.mp4"));
                var snapshot = Snapshot(source);
                var toolDraft = new ActionPreset { Target = source, UseWorkingFolder = false, Destination = comparison, DirectoryB = comparison,
                    ReferenceClip = reference, Selection = BatchSelection.AllVideos, DurationMinutes = 1, Start = 100, Padding = 4 };
                foreach (var workspace in Descendants(shell).OfType<WorkflowWorkspace>().ToArray())
                {
                    toolDraft.Action = workspace.Action; workspace.ApplyPreset(toolDraft);
                    shell.OpenTool(workspace.Action);
                    var analysis = workspace.AnalyzeAsync();
                    while (!analysis.IsCompleted) { Application.DoEvents(); Thread.Sleep(2); }
                    analysis.GetAwaiter().GetResult();
                    var contexts = Descendants(workspace).OfType<FileContextList>().Single();
                    Console.WriteLine($"MEASURE: {workspace.Action} review: {contexts.Bounds}, visible {contexts.Visible}, rows {contexts.Rows.Count}; table {contexts.Table.Bounds}, visible {contexts.Table.Visible}, handle {contexts.Table.IsHandleCreated}; location {contexts.PointToScreen(Point.Empty)}.");
                    Console.WriteLine($"MEASURE: native table visible {IsWindowVisible(contexts.Table.Handle)}; correct table at point {WindowFromPoint(contexts.Table.PointToScreen(new Point(20,20))) == contexts.Table.Handle}; actual row count {contexts.Table.RowCount}; DPI {shell.DeviceDpi}.");
                    if (workspace.Action == PresetAction.SeekDuplications)
                    {
                        using var renderedGrid = new Bitmap(contexts.Width, contexts.Height);
                        contexts.DrawToBitmap(renderedGrid, contexts.ClientRectangle);
                        renderedGrid.Save(Path.Combine(images, "embedded-grid.png"));
                    }
                    Check(contexts.Visible && contexts.Width > 400 && contexts.Height > 200, "Review controls remain visible inside the selected workflow");
                    Check(contexts.Rows.Count > 0, workspace.Action + ": valid configuration produces inspectable planned file rows");
                    var tabs = Descendants(workspace).OfType<DesktopButton>().Where(b => b.Kind == ButtonKind.Tab).ToArray();
                    var configure = tabs.Single(b => b.Text == "Configure");
                    var reviewTab = tabs.Single(b => b.Text == "Review files");
                    Check(reviewTab.Selected && !configure.Selected, workspace.Action + ": analysis activates the Review files tab");
                    configure.PerformClick(); Application.DoEvents();
                    Check(configure.Selected && !reviewTab.Selected && !contexts.Visible, workspace.Action + ": Configure switches back without discarding review rows");
                    reviewTab.PerformClick(); Application.DoEvents();
                    Check(contexts.Visible && contexts.Rows.Count > 0 && reviewTab.Selected, workspace.Action + ": Review files restores the retained preview");
                    if (workspace.Action == PresetAction.PrepareBatch)
                    {
                        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                        var run = (Button)typeof(WorkflowWorkspace).GetField("run", flags)!.GetValue(workspace)!;
                        var result = Descendants(workspace).Single(c => c.AccessibleName == "Operation result and recovery details");
                        Check(contexts.Rows.Any(r => r.Action == "Move") && contexts.Rows.All(r => r.Action != "Backup / move" && !r.Proposed.Contains("Backup:"))
                            && result.Text.Contains("No backup copies") && run.Enabled,
                            "Prepare Batch preview and summary show moves without backups");
                    }
                    Check(snapshot.SequenceEqual(Snapshot(source)), workspace.Action + ": workspace analysis preserves the configured source files");
                    Capture(shell, Path.Combine(images, "review-" + workspace.Action.ToString().ToLowerInvariant() + ".png"));
                }
                using (var started = new ManualResetEventSlim())
                {
                    var generatedLoad = shell.RunJobAsync("Generated progress burst", source, true, (p, token) =>
                    {
                        for (int i = 0; i < 100000; i++) p.Report(i, 100000, "Hashing synthetic fixture");
                        started.Set(); token.WaitHandle.WaitOne(); token.ThrowIfCancellationRequested();
                        return JobOutcome.Complete("unused");
                    });
                    while (!started.IsSet) { Application.DoEvents(); Thread.Sleep(2); }
                    timer.Restart(); shell.Navigate("Overview"); Application.DoEvents();
                    Check(timer.ElapsedMilliseconds < 100, "Warm navigation acknowledges within 100 ms during a 100,000-report burst");
                    var rejectedJob = shell.RunJobAsync("Conflicting command", "fixture", false, (_, _) => throw new Exception("Must not execute"));
                    Check(rejectedJob.GetAwaiter().GetResult() is null, "A conflicting foreground command cannot start a second job");
                    var controller = (JobController)typeof(MainShell).GetField("jobs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shell)!;
                    controller.Cancel();
                    while (!generatedLoad.IsCompleted) { Application.DoEvents(); Thread.Sleep(2); }
                    Check(generatedLoad.Result?.State == JobState.Cancelled, "Cancellation reports a final Cancelled state after the worker actually stops");
                }
                foreach (AppTheme theme in new[] { AppTheme.Light, AppTheme.Dark, AppTheme.System })
                {
                    DesktopTheme.Current = theme; DesktopTheme.Apply(shell); shell.Navigate("Overview"); Application.DoEvents();
                    Capture(shell, Path.Combine(images, "overview-" + theme.ToString().ToLowerInvariant() + ".png"));
                    shell.Navigate("Settings"); Application.DoEvents();
                    Descendants(shell).OfType<ComboBox>().Single(c => c.AccessibleName == "Theme").SelectedIndex = (int)theme;
                    Application.DoEvents();
                    var settingsTabs = Descendants(shell).OfType<TabControl>().Single(t => t.AccessibleName == "Settings sections");
                    foreach (TabPage section in settingsTabs.TabPages)
                    {
                        shell.OpenSettingsSection(section.Text); Application.DoEvents();
                        foreach (TabPage page in new[] { section }.Concat(Descendants(section).OfType<TabPage>()))
                        {
                            Check(!page.UseVisualStyleBackColor && Contrast(page.ForeColor, page.BackColor) >= 4.5,
                                $"{theme} Settings {section.Text} / {page.Text} has readable themed tab-page colors");
                        }
                        using var rendered = new Bitmap(section.Width, section.Height);
                        section.DrawToBitmap(rendered, section.ClientRectangle);
                        Check(Contrast(section.ForeColor, rendered.GetPixel(8, 48)) >= 4.5,
                            $"{theme} Settings {section.Text} paints a readable background instead of the native tab's white surface");
                        Capture(shell, Path.Combine(images, "settings-" + theme.ToString().ToLowerInvariant() + "-" + section.Text.Replace(" ", "-").ToLowerInvariant() + ".png"));
                    }
                    shell.OpenSettingsSection("General");
                    Capture(shell, Path.Combine(images, "settings-" + theme.ToString().ToLowerInvariant() + ".png"));
                }
                DesktopTheme.Current = AppTheme.Dark; DesktopTheme.Apply(shell);
                shell.OpenTool(PresetAction.ShuffleAndName); Application.DoEvents();
                var renameWorkspace = Descendants(shell).OfType<WorkflowWorkspace>().Single(w => w.Action == PresetAction.ShuffleAndName);
                Descendants(renameWorkspace).OfType<DesktopButton>().Single(b => b.Kind == ButtonKind.Tab && b.Text == "Configure").PerformClick();
                Capture(shell, Path.Combine(images, "rename-shuffle-dark.png"));
                shell.Size = new Size(900, 600); Application.DoEvents();
                var toolButtons = Descendants(shell).OfType<DesktopButton>().Where(b => b.Visible && b.Kind == ButtonKind.Tool).ToArray();
                var viewTabs = Descendants(renameWorkspace).OfType<DesktopButton>().Where(b => b.Kind == ButtonKind.Tab).ToArray();
                Check(toolButtons.Max(b => b.PointToScreen(Point.Empty).Y + b.Height) < viewTabs.Min(b => b.PointToScreen(Point.Empty).Y),
                    "Compact layout keeps tool choices visibly separated from workspace tabs");
                Capture(shell, Path.Combine(images, "rename-shuffle-compact.png"));
                shell.Size = new Size(900, 600); shell.Navigate("Archive"); Application.DoEvents(); Capture(shell, Path.Combine(images, "archive-compact.png"));
                foreach (PresetAction action in Enum.GetValues<PresetAction>())
                {
                    using var editor = new PresetEditorForm(new ActionPreset { Action = action }, source);
                    editor.Show(); Application.DoEvents(); Capture(editor, Path.Combine(images, "preset-" + action.ToString().ToLowerInvariant() + ".png"));
                }
                using (var confirmation = new ReviewConfirmation("Recycle fixture", comparison,
                    [new("fixture", "1", "Recycle", reference, "Keeper: " + Path.Combine(comparison, "other-copy.mp4"), "A / batch_0001", "0h 00m 02s", "0.1 MB", Bytes: 100000)], "Cancellation retains earlier successful recycling."))
                { confirmation.Show(); Application.DoEvents(); Capture(confirmation, Path.Combine(images, "exact-confirmation.png")); }
                using var viewer = new Form { ClientSize = new Size(1000, 650), Font = shell.Font };
                var grid = new FileContextList { Dock = DockStyle.Fill };
                var rows = Enumerable.Range(0, 10000).Select(i => new ContextRow("key-" + i, (i / 3).ToString(), "Keep", @"C:\library\very long folder context\clip-" + i + ".mp4", "Keep / Recycle", "A / batch_" + i / 3, "1h 12m 08s", "150 MB", true)).ToArray();
                grid.SetRows(rows); grid.SelectedKeys.Add("key-9999"); grid.SetFilter("clip-1.");
                Check(grid.SelectedKeys.SetEquals(["key-9999"]) && grid.Table.RowCount == 1, "Filtered 10,000-row review retains hidden selection by stable identity");
                grid.SetRows(rows);
                Check(grid.SelectedKeys.SetEquals(["key-9999"]), "Refreshing unchanged review rows preserves hidden file choices");
                grid.SetRows(rows.Select(r => r.Key == "key-9999" ? r with { Identity = "replacement-content" } : r).ToArray());
                Check(grid.SelectedKeys.Count == 0, "Refreshing a replaced file clears its previous recycle choice");
                grid.SetFilter(""); viewer.Controls.Add(grid); DesktopTheme.Apply(viewer); viewer.Show(); Application.DoEvents();
                Capture(viewer, Path.Combine(images, "duplicate-review-prototype.png"));
                var longRows = Enumerable.Range(0, 50000).Select(i => rows[i % rows.Length] with { Key = i.ToString() }).ToArray();
                timer.Restart(); grid.SetRows(longRows); Application.DoEvents();
                Console.WriteLine($"MEASURE: virtual 50,000-entry catalog rendered in {timer.ElapsedMilliseconds} ms; private memory {Process.GetCurrentProcess().PrivateMemorySize64 / 1_000_000d:0.0} MB.");
                Check(grid.Table.VirtualMode && grid.Table.RowCount == 50000, "Large catalog renders through virtual cells");
                using var signal = new InstanceActivation("ClipManagerTest-" + Guid.NewGuid()); int activations = 0;
                signal.Listen(shell, () => { activations++; shell.ActivateExisting(); }); shell.Hide(); signal.Signal();
                var timeout = Stopwatch.StartNew();
                while (activations == 0 && timeout.ElapsedMilliseconds < 3000) { Application.DoEvents(); Thread.Sleep(5); }
                Check(activations == 1 && shell.Visible, "Single-instance IPC activates the existing window without creating workers");
                var sameWorker = shell.Archive; shell.Close(); Application.DoEvents();
                Check(!shell.Visible && shell.Archive.Running, "Closing to tray leaves the new shell's continuous watcher running");
                shell.ActivateExisting();
                Check(ReferenceEquals(sameWorker, shell.Archive), "Hide and activation retain one Archive worker instance");
                var stopArchive = (Task)typeof(MainShell).GetMethod("StopArchiveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shell, [])!;
                while (!stopArchive.IsCompleted) { Application.DoEvents(); Thread.Sleep(5); }
                stopArchive.GetAwaiter().GetResult();
                Check(!shell.Archive.Running && !shell.Archives.Routes[0].Configuration.Settings.WatchContinuously, "New shell Stop drains Archive and persists watch auto-resume disabled");
                var shellHistory = (ActivityHistory)typeof(MainShell).GetField("history", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shell)!;
                Check(shellHistory.Entries.Any(e => e.Action == "Archive" && e.Finished is not null
                    && e.State is JobState.Cancelled or JobState.CompletedWithIssues
                    && e.Details.Contains("Copied and verified: " + shell.Archive.Status.Copied)),
                    "Background Archive stop records an accurate retained-copy outcome in the shared Activity history");
                shell.Navigate("Archive");
                var archivePage = Descendants(shell).OfType<ArchiveWorkspace>().Single();
                var preserveArchiveNames = Descendants(archivePage).OfType<CheckBox>().Single(c => c.Text == "Preserve original filename");
                Check(!preserveArchiveNames.Checked, "Archive filename preservation defaults to unchecked for existing routes");
                var archiveSettings = shell.Archives.Routes[0].Configuration.Settings.Clone();
                archiveSettings.VerifyExistingContent = true; archiveSettings.Speed = ArchiveSpeed.Fast; archiveSettings.SettlingSeconds = 0;
                archivePage.Apply(archiveSettings);
                var archiveMode = Descendants(archivePage).OfType<ComboBox>().Single(c => c.AccessibleName == "Archive run mode");
                Check(archiveMode.SelectedIndex == 2, "Archive exposes a separate full-content recheck mode");
                var archiveStart = Descendants(archivePage).OfType<Button>().Single(b => b.Text == "Start");
                archiveStart.PerformClick();
                timeout.Restart();
                while (shell.Archive.Running && timeout.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
                Check(!shell.Archive.Running && shell.Archive.Settings.VerifyExistingContent && shell.Archive.Status.AlreadyArchived > 0
                    && shell.Archive.Status.Unchanged == 0 && shell.Archive.Status.Failed == 0 && !shell.Archives.Routes[0].Configuration.Settings.WatchContinuously,
                    "Starting full recheck from the desktop reads existing content and persists run-once configuration");
                archivePage.RefreshStatus(); archiveMode.SelectedIndex = 0; archiveStart.PerformClick();
                timeout.Restart();
                while (shell.Archive.Running && timeout.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
                Check(!shell.Archive.Running && !shell.Archives.Routes[0].Configuration.Settings.VerifyExistingContent && shell.Archive.Status.Unchanged > 0
                    && shell.Archive.Status.AlreadyArchived == 0 && shell.Archive.Status.Copied == 0 && shell.Archive.Status.Failed == 0,
                    "Switching the desktop back to Run once uses saved receipts and skips unchanged clip content");
                archivePage.RefreshStatus(); Capture(shell, Path.Combine(images, "archive-cached-run.png"));
                var routePicker = Descendants(archivePage).OfType<ComboBox>().Single(c => c.AccessibleName == "Archive route");
                var addRoute = Descendants(archivePage).OfType<Button>().Single(b => b.Text == "Add route");
                var removeRoute = Descendants(archivePage).OfType<Button>().Single(b => b.Text == "Remove route");
                var nameRoute = Descendants(archivePage).OfType<TextBox>().Single(c => c.AccessibleName == "Archive route name");
                archiveMode.SelectedIndex = 1; archiveStart.PerformClick();
                addRoute.PerformClick();
                Check(shell.Archive.Running && routePicker.Items.Count == 2 && routePicker.SelectedIndex == 1,
                    "Adding a second archive route keeps the original continuous watch running");
                string finalSource = Directory.CreateDirectory(Path.Combine(data, "final-exports")).FullName;
                string finalArchive = Directory.CreateDirectory(Path.Combine(data, "archived-compilations")).FullName;
                archivePage.Apply(new ArchiveSettings { Sources = [finalSource], Destination = finalArchive,
                    WatchContinuously = true, Speed = ArchiveSpeed.Fast, SettlingSeconds = 0 });
                preserveArchiveNames.Checked = true;
                nameRoute.Text = "Final compilations"; archiveStart.PerformClick();
                var finalWorker = shell.Archives.Routes[1].Worker;
                write(Path.Combine(finalSource, "export.mp4"), 5, 120);
                timeout.Restart();
                while (finalWorker.Status.Copied != 1 && timeout.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
                archivePage.RefreshStatus();
                Check(finalWorker.Status.Copied == 1 && shell.Archive.Running && !removeRoute.Enabled,
                    "The native Archive page starts a second independent watcher and prevents removing a running route");
                Check(finalWorker.Settings.PreserveOriginalName && File.Exists(Path.Combine(finalArchive, "Unknown date", "export.mp4")),
                    "The Archive filename checkbox controls the actual filename of verified copies");
                var organize = Descendants(archivePage).OfType<Button>().Single(b => b.Text == "Organize by month…");
                var numberClips = Descendants(archivePage).OfType<Button>().Single(b => b.Text == "Number by creation time…");
                Check(!organize.Enabled && !numberClips.Enabled, "A running route cannot reorganize or renumber its archive");
                routePicker.SelectedIndex = 0;
                Check(!preserveArchiveNames.Checked, "Switching to the first route restores its own filename preference");
                Descendants(archivePage).OfType<Button>().Single(b => b.Text == "Pause").PerformClick();
                Check(shell.Archive.Status.Paused && !finalWorker.Status.Paused && finalWorker.Running,
                    "Switching routes makes Pause affect only the selected archive");
                routePicker.SelectedIndex = 1;
                Check(nameRoute.Text == "Final compilations" && archiveMode.SelectedIndex == 1 && preserveArchiveNames.Checked,
                    "Route selection restores its own saved name and continuous watch configuration");
                Descendants(archivePage).OfType<Button>().Single(b => b.Text == "Stop").PerformClick();
                timeout.Restart();
                while (finalWorker.Running && timeout.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
                Application.DoEvents(); archivePage.RefreshStatus();
                Check(!finalWorker.Running && shell.Archive.Running && !shell.Archives.Routes[1].Configuration.Settings.WatchContinuously,
                    "Native Stop persists only the selected route's stopped state and leaves the first archive running");
                string loose = Path.Combine(finalArchive, "earlier.mp4");
                MonthlyBatchChecks.WriteDated(loose, 7, 111, new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero), write);
                string moved = Path.Combine(finalArchive, "2026-11", "earlier.mp4");
                void Organize(bool confirm)
                {
                    bool reviewed = false;
                    using var timer = new System.Windows.Forms.Timer { Interval = 20 };
                    timer.Tick += (_, _) =>
                    {
                        if (Application.OpenForms.OfType<ArchiveMonthReview>().FirstOrDefault() is not { } dialog) return;
                        timer.Stop();
                        var list = Descendants(dialog).OfType<FileContextList>().Single();
                        reviewed = list.Rows is [{ Group: "2026-11", Action: "Move" } row] && row.Path == loose
                            && row.Proposed == moved && list.Table.Height > 80 && File.Exists(loose) && !File.Exists(moved);
                        if (!confirm) Capture(dialog, Path.Combine(images, "archive-month-review.png"));
                        Descendants(dialog).OfType<Button>().Single(b => confirm ? b.Text.StartsWith("Move 1 reviewed") : b.Text == "Cancel").PerformClick();
                    };
                    timer.Start();
                    var task = archivePage.OrganizeAsync();
                    while (!task.IsCompleted) { Application.DoEvents(); Thread.Sleep(5); }
                    task.GetAwaiter().GetResult();
                    Check(reviewed, "Organize by month previews exact archive paths and the original creation month before moving");
                }
                Organize(false);
                Check(File.Exists(loose) && !File.Exists(moved), "Closing the month preview leaves the old layout untouched");
                Organize(true);
                Check(!File.Exists(loose) && File.Exists(moved), "Confirmed organization moves the archived copy on the selected stopped route");
                var monthPicker = Descendants(archivePage).OfType<ComboBox>().Single(c => c.AccessibleName == "Catalog month");
                Descendants(archivePage).OfType<Button>().Single(b => b.Text == "Load archive details").PerformClick();
                timeout.Restart();
                while (!monthPicker.Enabled && timeout.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
                monthPicker.SelectedItem = "2026-11";
                var catalog = Descendants(archivePage).OfType<FileContextList>().Single(list => list.Table.Columns[0].HeaderText == "Month");
                Check(monthPicker.Items.Count == 3 && catalog.Rows.Count == 1 && catalog.Rows.Single().Path == moved,
                    "The month picker lists dated and undated clips separately and opens the updated archive path");
                Check(numberClips.Enabled && numberClips.Parent == preserveArchiveNames.Parent
                    && numberClips.Left >= preserveArchiveNames.Right, "The numbering button sits beside Preserve original filename on a stopped route");
                var scroll = archivePage.Controls.OfType<Panel>().Single(p => p.AutoScroll);
                scroll.ScrollControlIntoView(numberClips);
                Capture(shell, Path.Combine(images, "archive-numbering.png"));
                string decFolder = Directory.CreateDirectory(Path.Combine(finalArchive, "2026-12")).FullName;
                string decClip = Path.Combine(decFolder, "later.mp4");
                MonthlyBatchChecks.WriteDated(decClip, 4, 112, new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero), write);
                string numbered = Path.Combine(finalArchive, "2026-11", "1.mp4");
                bool reviewedMonth = false;
                using (var reviewTimer = new System.Windows.Forms.Timer { Interval = 20 })
                {
                    reviewTimer.Tick += (_, _) =>
                    {
                        if (Application.OpenForms.OfType<ArchiveMonthReview>().FirstOrDefault() is not { } dialog) return;
                        reviewTimer.Stop();
                        var picker = Descendants(dialog).OfType<ComboBox>().Single(c => c.AccessibleName == "Months to number");
                        var list = Descendants(dialog).OfType<FileContextList>().Single();
                        bool both = list.Rows.Count == 2 && picker.Items.Count == 3;
                        picker.SelectedItem = "2026-11";
                        reviewedMonth = both && list.Rows is [{ Action: "Rename" } row] && row.Path == moved
                            && row.Proposed == numbered && File.Exists(moved) && !File.Exists(numbered);
                        Capture(dialog, Path.Combine(images, "archive-numbering-review.png"));
                        Descendants(dialog).OfType<Button>().Single(b => b.Text == "Rename 1 reviewed clip").PerformClick();
                    };
                    reviewTimer.Start();
                    numberClips.PerformClick();
                    timeout.Restart();
                    while (!archivePage.Enabled && timeout.ElapsedMilliseconds < 15000) { Application.DoEvents(); Thread.Sleep(5); }
                }
                Check(reviewedMonth && File.Exists(numbered) && !File.Exists(moved) && File.Exists(decClip)
                    && !monthPicker.Enabled && preserveArchiveNames.Checked, "The numbering preview can rename one month without changing the other month or the route naming preference");
                removeRoute.PerformClick();
                Check(routePicker.Items.Count == 1 && shell.Archives.Routes.Count == 1 && Directory.GetFiles(finalArchive, "*.mp4", SearchOption.AllDirectories).Length == 3
                    && !monthPicker.Enabled && catalog.Rows.Count == 0,
                    "Removing a stopped route keeps its verified compilation files");
                var exit = (Task)typeof(MainShell).GetMethod("ExitAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shell, [false])!;
                while (!exit.IsCompleted) { Application.DoEvents(); Thread.Sleep(5); }
                exit.GetAwaiter().GetResult();
                Check(!shell.Archive.Running, "Responsive shutdown drains background work before closing");
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (error is not null) throw new Exception("UX checks failed", error);
    }
    private static IEnumerable<Control> Descendants(Control parent)
    { foreach (Control child in parent.Controls) { yield return child; foreach (var nested in Descendants(child)) yield return nested; } }
    private static void Updater(string parent)
    {
        string folder = Directory.CreateDirectory(Path.Combine(parent, "update ['quoted'] $literal `tick & (scope)")).FullName;
        string application = Path.Combine(folder, "existing.exe");
        string log = Path.Combine(folder, "recovery.log");
        File.WriteAllText(application, "original disposable executable fixture");
        string script = Path.Combine(folder, "update.ps1");
        File.WriteAllText(script, AppUpdater.BuildUpdateScript(int.MaxValue,
            Path.Combine(folder, "missing 'file' $(New-Item injected.txt) `x.exe"), application, log));
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = folder };
        foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        if (!process.WaitForExit(15000)) { process.Kill(); throw new Exception("Disposable updater recovery fixture timed out."); }
        Check(File.ReadAllText(application) == "original disposable executable fixture" && File.Exists(log)
            && Directory.GetFiles(folder, "*.update-backup").Length == 0 && !File.Exists(Path.Combine(folder, "injected.txt")),
            "Updater handles quoted/literal paths, restores the original on replacement failure, and records recovery without evaluating path contents");
        bool rejected = false;
        try { AppUpdater.ApplyUpdate(application); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "Updater rejects an invalid executable before launching its replacement helper");
    }
    private static void TransactionOwnership(string parent)
    {
        string folder = Directory.CreateDirectory(Path.Combine(parent, "ux-ownership")).FullName;
        string original = Path.Combine(folder, "original.mp4"); File.WriteAllText(original, "owned fixture");
        using (var transaction = new OperationTransaction())
        {
            OperationTransaction.Recycle(original);
            string staged = Directory.GetFiles(folder, "*.pending").Single();
            File.Move(staged, staged + ".retained"); File.WriteAllText(staged, "external replacement");
            bool rejected = false;
            try { transaction.Rollback(); } catch (IOException) { rejected = true; }
            Check(rejected && File.ReadAllText(staged) == "external replacement" && File.ReadAllText(staged + ".retained") == "owned fixture",
                "Rollback leaves an external staging replacement untouched and reports retained recovery content");
        }
        File.WriteAllText(original, "second owned fixture");
        using (var transaction = new OperationTransaction())
        {
            OperationTransaction.Recycle(original); string? recovery = null;
            transaction.Commit(CancellationToken.None, staged =>
            {
                recovery = staged + ".recovery"; File.Move(recovery, recovery + ".retained");
                File.WriteAllText(recovery, "external recovery replacement"); File.Delete(staged);
            });
            Check(recovery is not null && File.ReadAllText(recovery) == "external recovery replacement" && transaction.CleanupWarnings.Count == 1,
                "Committed cleanup never deletes another writer's recovery replacement and exposes its exact path");
        }
    }
    private static void Capture(Form form, string path)
    {
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        if (!form.Visible) form.Show();
        if (form is MainShell shell) typeof(MainShell).GetMethod("RefreshPresentation", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shell, []);
        form.BringToFront(); form.Activate(); form.Refresh(); Application.DoEvents();
        foreach (Control child in Descendants(form)) if (child.Visible) child.Refresh();
        Thread.Sleep(60); Application.DoEvents();
        using var bitmap = new Bitmap(form.Width, form.Height);
        using var graphics = Graphics.FromImage(bitmap);
        IntPtr device = graphics.GetHdc(); bool captured;
        try { captured = PrintWindow(form.Handle, device, 2); }
        finally { graphics.ReleaseHdc(device); }
        if (!captured) form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        bitmap.Save(path);
    }
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static double Contrast(Color a, Color b)
    {
        static double Luminance(Color color)
        {
            static double Linear(byte channel) { double value = channel / 255d; return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4); }
            return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        }
        double first = Luminance(a), second = Luminance(b);
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }
    private static string[] Snapshot(string path) => Directory.GetFiles(path, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(path, p) + ":" + Hash(p)).Order().ToArray();
    private static void Check(bool condition, string description)
    { if (!condition) throw new Exception(description); Console.WriteLine("PASS: " + description); }
}
