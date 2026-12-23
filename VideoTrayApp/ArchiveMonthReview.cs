namespace VideoTrayApp;

internal sealed class ArchiveMonthReview : Form
{
    internal ArchiveMonthPlan ReviewedPlan { get; private set; }

    internal ArchiveMonthReview(ArchiveMonthPlan plan)
    {
        ReviewedPlan = plan;
        Text = plan.Numbering ? "Number archive clips by creation time" : "Organize archive by month";
        Font = DesktopTheme.BodyFont;
        ClientSize = new Size(1050, 660);
        MinimumSize = new Size(680, 560);
        StartPosition = FormStartPosition.CenterParent;
        Padding = new Padding(16);
        var header = DesktopTheme.Stack();
        var summary = DesktopTheme.Text("");
        DesktopTheme.Add(header, summary);
        DesktopTheme.Add(header, DesktopTheme.Text((plan.Numbering
            ? "The earliest recording in each month becomes 1.mp4. Numbering uses the creation time embedded in each MP4. "
            : "Review the moves below. Filenames stay the same unless occupied. No copies are deleted. ")
            + "On cancellation or failure, Clips Manager will try to restore the original paths."));
        var files = new FileContextList(contextOnly: true) { Dock = DockStyle.Fill };
        files.Table.Columns[0].HeaderText = "Month";
        files.Table.Columns[0].Width = 95;
        files.Table.Columns[3].HeaderText = "MP4 created (local)";
        files.Table.Columns[3].Width = 190;
        files.Table.Columns[4].HeaderText = plan.Numbering ? "Rename to" : "Move to";
        files.Table.Columns[4].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        files.Table.Columns[4].MinimumWidth = 220;
        files.Table.Columns[5].Visible = files.Table.Columns[7].Visible = false;
        files.Table.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex == 4 && e.Value is string target && Path.IsPathFullyQualified(target))
                e.Value = Path.GetRelativePath(plan.Root, target);
        };
        string verb = plan.Numbering ? "Rename" : "Move";
        files.SetContextSummary($"All rows marked {verb} will change, including those hidden by the filter.");
        var cancel = DesktopTheme.Button("Cancel", () => DialogResult = DialogResult.Cancel);
        var move = DesktopTheme.Button(verb, () => DialogResult = DialogResult.OK);
        void Display(ArchiveMonthPlan selected)
        {
            ReviewedPlan = selected;
            summary.Text = $"{selected.Root}\n{selected.Summary}";
            files.SetRows(selected.Moves.Select(m => m.ReviewRow(selected.Numbering))
                .Concat(selected.Undated.Select(path => new ContextRow(path, "Unknown", "Skip", path, "Leave in place", "No MP4 creation date", "", "")))
                .Concat(selected.OutsideMonth.Select(path => new ContextRow(path, "", "Skip", path, "Leave in place", "Outside folder month", "", ""))).ToArray());
            int count = selected.RenameCount;
            move.Enabled = count > 0;
            move.Text = move.AccessibleName = count == 1 ? $"{verb} 1 reviewed clip" : $"{verb} {count:N0} reviewed clips";
        }
        if (plan.Numbering)
        {
            var month = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Months to number", Width = 160 };
            month.Items.Add("All months");
            month.Items.AddRange(plan.Moves.Select(m => m.Month).Distinct().OrderDescending(StringComparer.Ordinal).ToArray());
            month.SelectedIndex = 0;
            month.SelectedIndexChanged += (_, _) => Display(month.SelectedIndex == 0 ? plan : plan.ForMonth(month.Text));
            DesktopTheme.Add(header, DesktopTheme.Actions(DesktopTheme.Text("Months to number"), month));
        }
        Display(plan);
        move.Tag = CommandRole.Primary;
        var commands = DesktopTheme.Actions(cancel, move);
        commands.Dock = DockStyle.Bottom;
        Controls.Add(files); Controls.Add(commands); Controls.Add(header);
        CancelButton = cancel; AcceptButton = cancel; ActiveControl = cancel;
        DesktopTheme.Apply(this);
    }
}
