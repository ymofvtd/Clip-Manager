namespace VideoTrayApp;

internal sealed class ArchiveWorkspace : UserControl
{
    private readonly ArchiveManager manager;
    private ArchiveRoute route;
    private ArchiveWorker worker => route.Worker;
    private readonly ComboBox routes = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280, AccessibleName = "Archive route" };
    private readonly TextBox routeName = new() { Width = 280, AccessibleName = "Archive route name" };
    private readonly Label routeSummary = DesktopTheme.Text("");
    private readonly Button removeRoute;
    private bool selectingRoute;
    private readonly string dataFolder;
    private readonly MainShell shell;
    private readonly CheckBox includeSubfolders = new() { AutoSize = true, Anchor = AnchorStyles.Left, Text = "Include clips from other subfolders" };
    private readonly Button organize, numberClips;
    private readonly Label organizationStatus = DesktopTheme.Text("");
    private readonly Action stateChanged;
    private readonly SourceFolderList sources = new();
    private readonly PathPicker destination;
    private readonly CheckBox preserveOriginalName = new() { Text = "Preserve original filename", AutoSize = true, Anchor = AnchorStyles.Left, AccessibleName = "Preserve original filename" };
    private readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, AccessibleName = "Archive run mode" };
    private readonly ComboBox speed = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, AccessibleName = "Archive speed" };
    private readonly NumericUpDown interval = new() { Minimum = 0, Maximum = 86400, Value = 120, Width = 100, AccessibleName = "Seconds between clip starts" };
    private readonly NumericUpDown settling = new() { Minimum = 0, Maximum = 3600, Value = 10, Width = 100, AccessibleName = "Settle seconds" };
    private readonly NumericUpDown bandwidth = new() { Minimum = 1, Maximum = 10000, Value = 20, Width = 100, AccessibleName = "Aggregate megabytes per second" };
    private readonly CheckBox limit = new() { Text = "Limit aggregate content I/O (decimal MB/s)", Checked = true, AutoSize = true };
    private readonly Label status = DesktopTheme.Text("");
    private readonly Label warning = DesktopTheme.Text("");
    private readonly DetailsBox log = new() { Multiline = true, ReadOnly = true, Height = 160, ScrollBars = ScrollBars.Vertical };
    private readonly FileContextList pending = new();
    private readonly FileContextList catalog = new(contextOnly: true);
    private readonly ComboBox catalogMonth = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145, AccessibleName = "Catalog month", Enabled = false };
    private readonly Button start, pause, resume, stop;
    private readonly TableLayoutPanel config;
    private int reconcileSeconds = 300;
    private bool loadingCatalog;
    private (ArchiveEntry Entry, string Location, string Month)[] loadedCatalog = [];
    private int catalogPage;
    private const int CatalogPageSize = 1000;
    private readonly Label catalogPageStatus = DesktopTheme.Text("Catalog has not been loaded.");
    private readonly Label capacity = DesktopTheme.Text("Destination capacity has not been checked.");
    private readonly Button previousPage, nextPage;

    internal ArchiveWorkspace(MainShell shell, UiPreferences preferences, Func<string> workingFolder, Action managePresets, Action stateChanged)
    {
        this.shell = shell; manager = shell.Archives; route = manager.Routes[0]; dataFolder = shell.DataFolder;
        this.stateChanged = stateChanged;
        Font = DesktopTheme.BodyFont; Dock = DockStyle.Fill; SuspendLayout();
        destination = new("Archive destination — independent of the working folder", recent: preferences.RecentPaths);
        mode.Items.AddRange(["Run once", "Watch continuously", "Recheck all content once"]); mode.SelectedIndex = 0;
        speed.Items.AddRange(["Fast", "Slow"]); speed.SelectedIndex = 1;
        var page = DesktopTheme.Stack(); page.SuspendLayout();
        DesktopTheme.Add(page, DesktopTheme.Text("Archive copies and verifies new clips by creation month. Stop the route to organize earlier copies by month."));
        removeRoute = DesktopTheme.Button("Remove route", () =>
        {
            try
            {
                manager.Remove(route); route = manager.Routes[0]; ReloadRoutes(); ApplyRoute(); stateChanged();
            }
            catch (Exception ex) { warning.Text = ex.Message; }
        });
        DesktopTheme.Add(page, DesktopTheme.Actions(DesktopTheme.Text("Archive route"), routes, DesktopTheme.Button("Add route", () =>
        {
            try
            {
                SaveCurrentRoute(); route = manager.Add(); ReloadRoutes(); ApplyRoute(); stateChanged();
            }
            catch (Exception ex) { warning.Text = ex.Message; }
        }), removeRoute));
        DesktopTheme.Add(page, DesktopTheme.Text("Each route has its own sources, destination, mode and controls. Start multiple routes to watch clips and final exports together. Switching routes keeps the others running."));
        DesktopTheme.Add(page, routeSummary);
        var presets = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280, AccessibleName = "Archive preset" };
        var saved = new List<ActionPreset>();
        void Reload()
        {
            try
            {
                saved = PresetStore.Load(Path.Combine(dataFolder, "presets.json")).Presets.Where(p => p.Action == PresetAction.Archive).ToList();
                presets.Items.Clear(); presets.Items.Add("Current configuration"); presets.Items.AddRange(saved.Select(p => (object)p.Name).ToArray()); presets.SelectedIndex = 0;
            }
            catch (Exception ex) { warning.Text = "Presets could not be read: " + ex.Message; }
        }
        presets.DropDown += (_, _) => Reload(); Reload();
        DesktopTheme.Add(page, DesktopTheme.Actions(DesktopTheme.Text("Preset"), presets, DesktopTheme.Button("Apply preset", () =>
        {
            if (worker.Running) { warning.Text = "Stop this route before applying a preset."; return; }
            if (presets.SelectedIndex > 0) { Apply(saved[presets.SelectedIndex - 1].ArchiveConfiguration(workingFolder())); warning.Text = "Preset applied to this route. Archive presets run once."; }
        }), DesktopTheme.Button("Save preset…", () =>
        {
            try
            {
                var preset = new ActionPreset { Action = PresetAction.Archive, UseWorkingFolder = false, ArchiveSources = sources.Paths,
                    Destination = destination.Value, ArchiveSpeed = speed.SelectedIndex == 0 ? ArchiveSpeed.Fast : ArchiveSpeed.Slow,
                    ArchivePreserveOriginalName = preserveOriginalName.Checked,
                    ArchiveIntervalSeconds = (int)interval.Value, ArchiveSettlingSeconds = (int)settling.Value, ArchiveMegabytesPerSecond = limit.Checked ? (int)bandwidth.Value : null };
                using var editor = new PresetEditorForm(preset, workingFolder());
                if (editor.ShowDialog(FindForm()) != DialogResult.OK) return;
                var store = PresetStore.Load(Path.Combine(dataFolder, "presets.json")); store.Presets.Add(editor.Preset); store.Save(Path.Combine(dataFolder, "presets.json")); Reload();
            }
            catch (Exception ex) { warning.Text = "Preset could not be saved: " + ex.Message; }
        }), DesktopTheme.Button("Manage presets…", managePresets)));
        config = DesktopTheme.Stack(); config.Padding = new Padding(0);
        DesktopTheme.Add(config, DesktopTheme.Actions(DesktopTheme.Text("Route name"), routeName, DesktopTheme.Button("Save route", () =>
        {
            try { SaveCurrentRoute(); ReloadRoutes(); warning.Text = "Route saved. Start this route to begin archiving."; stateChanged(); }
            catch (Exception ex) { warning.Text = ex.Message; }
        })));
        DesktopTheme.Add(config, sources); DesktopTheme.Add(config, destination);
        DesktopTheme.Add(config, DesktopTheme.Text(ArchivePaths.MonthHelp));
        organize = DesktopTheme.Button("Organize by month…", async () => await OrganizeAsync());
        DesktopTheme.Add(config, DesktopTheme.Actions(organize, includeSubfolders));
        DesktopTheme.Add(config, DesktopTheme.Text("Preview moves for loose MP4s in this destination. Including subfolders also moves clips out of batches. Month folders, Unknown date, Backup and undated clips stay in place."));
        numberClips = DesktopTheme.Button("Number by creation time…", async () => await OrganizeAsync(numbering: true));
        DesktopTheme.Add(config, DesktopTheme.Actions(preserveOriginalName, numberClips));
        DesktopTheme.Add(config, DesktopTheme.Text("Preserve original filename applies to new copies. Conflicts add __1, __2, …\n"
            + "Number existing clips in one or all months, starting at 1.mp4 for the earliest recording in each month."));
        DesktopTheme.Add(config, organizationStatus);
        DesktopTheme.Add(config, DesktopTheme.Actions(DesktopTheme.Button("Check destination capacity", async () => await CheckCapacityAsync()), capacity));
        DesktopTheme.Add(config, DesktopTheme.Actions(DesktopTheme.Text("Mode"), mode, DesktopTheme.Text("Speed"), speed));
        var advanced = DesktopTheme.Stack(); advanced.Padding = new Padding(0); advanced.Visible = false;
        DesktopTheme.Add(advanced, DesktopTheme.Actions(DesktopTheme.Text("Seconds between clip starts (Slow)"), interval,
            DesktopTheme.Text("Settle seconds"), settling));
        DesktopTheme.Add(advanced, DesktopTheme.Actions(limit, bandwidth));
        DesktopTheme.Add(config, DesktopTheme.Button("Advanced scheduling and I/O…", () => advanced.Visible = !advanced.Visible));
        DesktopTheme.Add(config, advanced);
        DesktopTheme.Add(config, DesktopTheme.Text("Slow defaults: one clip per 120 seconds; 20 MB/s aggregate reads/writes/verification; 10-second settling. Fast has no application I/O cap."));
        DesktopTheme.Add(page, config);
        start = DesktopTheme.Button("Start", Start);
        start.Tag = CommandRole.Primary;
        pause = DesktopTheme.Button("Pause", () => worker.Pause());
        resume = DesktopTheme.Button("Resume", () => worker.Resume());
        stop = DesktopTheme.Button("Stop", async () => await StopAsync());
        var commands = DesktopTheme.Actions(start, pause, resume, stop,
            DesktopTheme.Button("Retry / reconcile", () => worker.RequestReconciliation())); commands.Dock = DockStyle.Bottom; commands.Padding = new Padding(8);
        DesktopTheme.Add(page, DesktopTheme.Text("Controls apply to the selected route. Pause retains watching. Stop disables its watch auto-resume. Save route or switch routes to retain edits; Start begins copying. Navigating away keeps all routes running."));
        DesktopTheme.Add(page, warning); DesktopTheme.Add(page, status);
        DesktopTheme.Add(page, DesktopTheme.Text("Pending files and retry issues (bounded to 4,096 paths)")); DesktopTheme.Add(page, pending);
        DesktopTheme.Add(page, DesktopTheme.Text("Archive log — the latest 200 events")); DesktopTheme.Add(page, log);
        catalog.Table.Columns[0].HeaderText = "Month";
        catalog.Table.Columns[0].Width = 95;
        catalog.SetContextSummary("Select a clip to see its origin or open its folder.");
        catalogMonth.SelectedIndexChanged += (_, _) => { catalogPage = 0; ShowCatalogPage(); };
        DesktopTheme.Add(page, DesktopTheme.Actions(DesktopTheme.Button("Load archive details", async () => await LoadCatalogAsync()),
            DesktopTheme.Text("Catalog month"), catalogMonth));
        DesktopTheme.Add(page, DesktopTheme.Text("Run once and Watch continuously skip verified clips after checking source and archive file metadata. Choose Recheck all content once for a full integrity check that reads every clip."));
        previousPage = DesktopTheme.Button("Previous catalog page", () => { catalogPage--; ShowCatalogPage(); });
        nextPage = DesktopTheme.Button("Next catalog page", () => { catalogPage++; ShowCatalogPage(); });
        previousPage.Enabled = nextPage.Enabled = false;
        DesktopTheme.Add(page, DesktopTheme.Actions(previousPage, nextPage, catalogPageStatus));
        DesktopTheme.Add(page, catalog);
        destination.ValueChanged += (_, _) => { ClearCatalog(); organizationStatus.Text = ""; includeSubfolders.Checked = false; };
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true }; scroll.Controls.Add(page); Controls.Add(scroll); Controls.Add(commands);
        try
        {
            ReloadRoutes(); ApplyRoute();
            if (manager.Routes.Count == 1 && !worker.Running && PresetStore.Load(Path.Combine(dataFolder, "presets.json")).DefaultFor(PresetAction.Archive) is { } preset)
            { Apply(preset.ArchiveConfiguration(workingFolder())); warning.Text = "Default Archive preset filled the next-run configuration. Review before Start; presets run once."; }
        }
        catch (Exception ex) { warning.Text = "Settings need attention; saved configuration retained. " + ex.Message; }
        routes.SelectedIndexChanged += (_, _) => SwitchRoute();
        RefreshStatus(); page.ResumeLayout(false); ResumeLayout(false);
    }
    private void ReloadRoutes()
    {
        selectingRoute = true;
        try { routes.Items.Clear(); routes.Items.AddRange(manager.Routes.Cast<object>().ToArray()); routes.SelectedItem = route; }
        finally { selectingRoute = false; }
    }
    private void SwitchRoute()
    {
        if (selectingRoute || routes.SelectedItem is not ArchiveRoute next || next == route) return;
        try { SaveCurrentRoute(); route = next; ReloadRoutes(); ApplyRoute(); }
        catch (Exception ex) { ReloadRoutes(); warning.Text = ex.Message; }
    }
    private void ApplyRoute()
    {
        routeName.Text = route.Configuration.Name;
        Apply(worker.Running ? worker.Settings : route.Configuration.Settings);
        ClearCatalog();
        capacity.Text = "Destination capacity has not been checked."; warning.Text = "";
        RefreshStatus();
    }
    private ArchiveSettings ReadSettings() => new() { Sources = sources.Paths, Destination = destination.Value,
        PreserveOriginalName = preserveOriginalName.Checked,
        WatchContinuously = mode.SelectedIndex == 1, VerifyExistingContent = mode.SelectedIndex == 2,
        Speed = speed.SelectedIndex == 0 ? ArchiveSpeed.Fast : ArchiveSpeed.Slow, IntervalSeconds = (int)interval.Value,
        SettlingSeconds = (int)settling.Value, MegabytesPerSecond = limit.Checked ? (int)bandwidth.Value : null, ReconcileSeconds = reconcileSeconds };
    private void SaveCurrentRoute()
    {
        if (!worker.Running) manager.Save(route, ReadSettings(), routeName.Text);
    }
    internal void ReloadSelectedRoute() => ApplyRoute();
    internal void Apply(ArchiveSettings settings)
    {
        includeSubfolders.Checked = false; organizationStatus.Text = "";
        sources.Paths = settings.Sources; destination.Value = settings.Destination;
        preserveOriginalName.Checked = settings.PreserveOriginalName;
        mode.SelectedIndex = settings.WatchContinuously ? 1 : settings.VerifyExistingContent ? 2 : 0;
        speed.SelectedIndex = settings.Speed == ArchiveSpeed.Fast ? 0 : 1;
        interval.Value = Math.Clamp(settings.IntervalSeconds, 0, 86400); settling.Value = Math.Clamp(settings.SettlingSeconds, 0, 3600);
        limit.Checked = settings.MegabytesPerSecond.HasValue; bandwidth.Value = Math.Clamp(settings.MegabytesPerSecond ?? 20, 1, 10000);
        reconcileSeconds = settings.ReconcileSeconds;
    }
    private void Start()
    {
        try
        {
            manager.Start(route, ReadSettings(), routeName.Text); ReloadRoutes(); warning.Text = ""; stateChanged();
        }
        catch (Exception ex) { warning.Text = ex.Message; }
    }
    private async Task StopAsync()
    {
        stop.Enabled = false;
        var stoppedRoute = route;
        try { await manager.StopAsync(stoppedRoute, disableResume: true); await UiThread.Switch(this); if (!IsDisposed) { if (route == stoppedRoute) ApplyRoute(); stateChanged(); } }
        catch (Exception ex) { await UiThread.Switch(this); if (!IsDisposed) warning.Text = "Stop could not be completed or saved: " + ex.Message; }
    }
    internal void RefreshStatus()
    {
        if (IsDisposed) return;
        var value = worker.Status;
        config.Enabled = !value.Running;
        removeRoute.Enabled = manager.Routes.Count > 1 && !value.Running;
        routeSummary.Text = string.Join(Environment.NewLine, manager.Routes.Select(item =>
        {
            var snapshot = item.Worker.Status;
            return $"{item}: {DesktopTheme.StateLabel(snapshot.State)}; {snapshot.Queued} pending; {snapshot.Copied} copied → {item.Configuration.Settings.Destination}";
        }));
        numberClips.Enabled = organize.Enabled = start.Enabled = !value.Running && !shell.IsBusy; pause.Enabled = value.Running && !value.Paused;
        resume.Enabled = value.Running && value.Paused; stop.Enabled = value.Running;
        status.Text = $"{DesktopTheme.StateLabel(value.State)} • {value.Queued} pending • {value.Copied} copied and verified • {value.AlreadyArchived} already archived (content rechecked) • {value.Failed} failed/retrying\n" +
            $"Skipped unchanged (metadata checked, latest scan): {value.Unchanged}\n" +
            $"Last successful verification: {value.LastSuccess?.ToLocalTime().ToString("g") ?? "none"}\n{value.Current}\n{value.Warning}\n" +
            (value.UnavailableRoots.Length > 0 ? "Unavailable roots: " + string.Join("; ", value.UnavailableRoots) + "\nReconnect the drive; automatic reconciliation will retry." : "");
        string nextLog = string.Join(Environment.NewLine, value.Log);
        if (log.Text != nextLog) log.Text = nextLog;
        if (Visible) pending.SetRows(worker.Pending.Select(p => new ContextRow(p.Path, "", "Pending", p.Path,
            $"Attempt {p.Attempts}; next {p.NextAttempt.ToLocalTime():g}: {p.Reason}", Path.GetDirectoryName(p.Path)!, "", "")).ToArray(), reset: false);
    }
    internal async Task OrganizeAsync(bool numbering = false)
    {
        if (shell.IsBusy || worker.Running || !Enabled) return;
        string folder = destination.Value;
        string action = numbering ? "Number archive clips by creation time" : "Organize archive by month";
        bool recursive = includeSubfolders.Checked;
        try
        {
            manager.ValidateOrganization(route, folder, sources.Paths);
            Enabled = false;
            ArchiveMonthPlan? plan = null;
            var preview = await shell.RunJobAsync(action + " — preview", folder, true, (progress, ct) =>
            {
                plan = numbering ? ArchiveMonthPlan.AnalyzeNumbering(folder, dataFolder, progress, ct)
                    : ArchiveMonthPlan.Analyze(folder, dataFolder, recursive, progress, ct);
                return new(plan.RenameCount > 0 ? JobState.ReadyToReview : plan.Errors.Count > 0 ? JobState.CompletedWithIssues : JobState.Completed,
                    plan.Summary + ClipIdentifier.FormatErrors(plan.Errors.ToList()));
            });
            await UiThread.Switch(this);
            if (IsDisposed || preview is null || folder != destination.Value) return;
            organizationStatus.Text = preview.Details;
            if (preview.State != JobState.ReadyToReview || plan is null) return;
            using var review = new ArchiveMonthReview(plan);
            if (review.ShowDialog(shell) != DialogResult.OK)
            {
                organizationStatus.Text = "Preview closed. No archive files changed.";
                return;
            }
            plan = review.ReviewedPlan;
            manager.ValidateOrganization(route, folder, sources.Paths);
            var outcome = await shell.RunJobAsync(action, plan.Root, false, (progress, ct) =>
                new(plan.Errors.Count > 0 ? JobState.CompletedWithIssues : JobState.Completed,
                    plan.Execute(progress, ct) + ClipIdentifier.FormatErrors(plan.Errors.ToList())));
            await UiThread.Switch(this);
            if (IsDisposed || outcome is null) return;
            ClearCatalog();
            if (!numbering) includeSubfolders.Checked = false;
            organizationStatus.Text = outcome.Details;
        }
        catch (Exception ex) { if (!IsDisposed) organizationStatus.Text = ex.Message; }
        finally { if (!IsDisposed) { Enabled = true; RefreshStatus(); } }
    }
    private void ClearCatalog()
    {
        loadedCatalog = [];
        catalogMonth.Items.Clear(); catalogMonth.Enabled = false;
        catalog.SetFilter(""); catalog.SetRows([]);
        catalogPageStatus.Text = "Catalog has not been loaded."; previousPage.Enabled = nextPage.Enabled = false;
    }
    private async Task LoadCatalogAsync()
    {
        if (loadingCatalog) return;
        loadingCatalog = true; string path = destination.Value; warning.Text = "Loading catalog…";
        try
        {
            var locations = await Task.Run(() => ArchiveIndex.Load(ArchiveIndex.IndexPath(dataFolder, path), path).CatalogLocations().ToArray());
            await UiThread.Switch(this);
            if (IsDisposed || path != destination.Value) return;
            string? previousMonth = catalogMonth.SelectedItem as string;
            loadedCatalog = locations;
            catalogMonth.Items.Clear();
            catalogMonth.Items.Add("All months");
            foreach (string month in locations.Select(item => item.Month).Distinct().OrderBy(m => m == ArchivePaths.UnknownMonth).ThenByDescending(m => m, StringComparer.Ordinal))
                catalogMonth.Items.Add(month);
            catalogMonth.Enabled = locations.Length > 0;
            catalogMonth.SelectedIndex = previousMonth is null ? 0 : Math.Max(0, catalogMonth.Items.IndexOf(previousMonth));
            warning.Text = "Catalog loaded. Choose a month to filter across all pages.";
        }
        catch (Exception ex) { await UiThread.Switch(this); if (!IsDisposed) warning.Text = "Catalog could not be read: " + ex.Message; }
        finally { loadingCatalog = false; }
    }
    private void ShowCatalogPage()
    {
        if (catalogMonth.SelectedIndex < 0) return;
        string? month = catalogMonth.SelectedItem as string;
        var locations = catalogMonth.SelectedIndex == 0 ? loadedCatalog : loadedCatalog.Where(item => item.Month == month);
        int total = locations.Count();
        int count = Math.Max(1, (total + CatalogPageSize - 1) / CatalogPageSize);
        catalogPage = Math.Clamp(catalogPage, 0, count - 1);
        var rows = locations.Skip(catalogPage * CatalogPageSize).Take(CatalogPageSize).Select(item => new ContextRow(item.Location, item.Month, "Indexed", item.Location,
            "Previous content identity: " + item.Entry.Identity.Hash, string.Join("; ", item.Entry.Sources.Select(s => s.RootLabel + " / " + s.OriginalName).Distinct()),
            WorkflowWorkspace.Duration(item.Entry.Identity.Duration), WorkflowWorkspace.FormatSize(item.Entry.Identity.Size), Bytes: item.Entry.Identity.Size,
            Identity: ArchiveIndex.OriginDetails(item.Entry), Created: item.Entry.EmbeddedCreatedUtc)).ToArray();
        catalog.SetRows(rows); catalogPageStatus.Text = $"Page {catalogPage + 1} of {count}; {total:N0} locations; up to {CatalogPageSize:N0} per page.";
        previousPage.Enabled = catalogPage > 0; nextPage.Enabled = catalogPage + 1 < count;
    }
    private async Task CheckCapacityAsync()
    {
        string path = destination.Value; capacity.Text = "Checking capacity…";
        try
        {
            string value = await Task.Run(() =>
            {
                if (!Directory.Exists(path)) return "Destination unavailable. Saved path retained; reconnect before Start.";
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
                return $"Available: {WorkflowWorkspace.FormatSize(drive.AvailableFreeSpace)}; checked {DateTime.Now:g}. Actual copying may still fail as capacity changes.";
            });
            await UiThread.Switch(this); if (!IsDisposed && path == destination.Value) capacity.Text = value;
        }
        catch (Exception ex) { await UiThread.Switch(this); if (!IsDisposed) capacity.Text = "Capacity unknown: " + ex.Message; }
    }
}
