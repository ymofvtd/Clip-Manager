namespace VideoTrayApp;

internal sealed class ArchiveMonthReview : Form
{
    internal ArchiveMonthReview(ArchiveMonthPlan plan)
    {
        Text = "Organize archive by month";
        Font = DesktopTheme.BodyFont;
        ClientSize = new Size(1050, 660);
        MinimumSize = new Size(680, 560);
        StartPosition = FormStartPosition.CenterParent;
        Padding = new Padding(16);
        var header = DesktopTheme.Stack();
        DesktopTheme.Add(header, DesktopTheme.Text($"{plan.Root}\n{plan.Summary}"));
        DesktopTheme.Add(header, DesktopTheme.Text("Review the moves below. Filenames stay the same unless occupied. No copies are deleted. "
            + "On cancellation or failure, Clips Manager will try to restore the original paths."));
        var files = new FileContextList(contextOnly: true) { Dock = DockStyle.Fill };
        files.Table.Columns[0].HeaderText = "Month";
        files.Table.Columns[0].Width = 95;
        files.Table.Columns[3].HeaderText = "MP4 created (local)";
        files.Table.Columns[3].Width = 190;
        files.Table.Columns[4].HeaderText = "Move to";
        files.Table.Columns[4].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        files.Table.Columns[4].MinimumWidth = 220;
        files.Table.Columns[5].Visible = files.Table.Columns[7].Visible = false;
        files.Table.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex == 4 && e.Value is string target && Path.IsPathFullyQualified(target))
                e.Value = Path.GetRelativePath(plan.Root, target);
        };
        files.SetContextSummary("All rows marked Move will be organized, including those hidden by the filter.");
        files.SetRows(plan.Moves.Select(m => m.ReviewRow()).Concat(plan.Undated.Select(path =>
            new ContextRow(path, "Unknown", "Skip", path, "Leave in place", "No MP4 creation date", "", ""))).ToArray());
        var cancel = DesktopTheme.Button("Cancel", () => DialogResult = DialogResult.Cancel);
        var move = DesktopTheme.Button(plan.Moves.Count == 1 ? "Move 1 reviewed clip" : $"Move {plan.Moves.Count:N0} reviewed clips",
            () => DialogResult = DialogResult.OK);
        move.Enabled = plan.Moves.Count > 0;
        move.Tag = CommandRole.Primary;
        var commands = DesktopTheme.Actions(cancel, move);
        commands.Dock = DockStyle.Bottom;
        Controls.Add(files); Controls.Add(commands); Controls.Add(header);
        CancelButton = cancel; AcceptButton = cancel; ActiveControl = cancel;
        DesktopTheme.Apply(this);
    }
}
