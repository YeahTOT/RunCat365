using System.Globalization;
using RunCat365.Properties;

namespace RunCat365;

internal sealed class RemoteProfilesForm : Form
{
    private readonly ListBox list = new() { Dock = DockStyle.Fill, DisplayMember = nameof(RemoteProfile.Name) };
    private readonly TextBox name = new() { Dock = DockStyle.Fill, MaxLength = 60 };
    private readonly TextBox host = new() { Dock = DockStyle.Fill, MaxLength = 253 };
    private readonly TextBox user = new() { Dock = DockStyle.Fill, MaxLength = 64 };
    private readonly TextBox port = new() { Dock = DockStyle.Fill, MaxLength = 5 };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(560, 0) };
    private readonly List<RemoteProfile> profiles;
    private readonly CancellationTokenSource stopping = new();
    private readonly Button test;
    private readonly Button save;
    private bool closed;

    internal IReadOnlyList<RemoteProfile> Profiles => profiles;

    internal RemoteProfilesForm(IEnumerable<RemoteProfile> loaded)
    {
        profiles = loaded.ToList();
        Text = Strings.RemoteManageTitle;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(520, 480);
        ClientSize = new Size(610, 480);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(12),
            ColumnCount = 2,
            RowCount = 9,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (var i = 1; i < 9; i++) table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        table.Controls.Add(list, 0, 0);
        table.SetColumnSpan(list, 2);
        list.SelectedIndexChanged += (_, _) => ShowSelected();
        AddRow(table, 1, Strings.RemoteDisplayName, name);
        AddRow(table, 2, Strings.RemoteHost, host);
        AddRow(table, 3, Strings.RemoteUser, user);
        AddRow(table, 4, Strings.RemotePort, port);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        buttons.Controls.Add(Button(Strings.RemoteNew, () => { list.ClearSelected(); ShowSelected(); name.Focus(); }));
        buttons.Controls.Add(Button(Strings.RemoteAddUpdate, AddOrUpdate));
        buttons.Controls.Add(Button(Strings.RemoteRemove, Remove));
        test = Button(Strings.RemoteTest, () => _ = TestAsync());
        buttons.Controls.Add(test);
        table.Controls.Add(buttons, 0, 5);
        table.SetColumnSpan(buttons, 2);

        var help = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Text = Strings.RemoteHelp,
        };
        table.Controls.Add(help, 0, 6);
        table.SetColumnSpan(help, 2);
        table.Controls.Add(status, 0, 7);
        table.SetColumnSpan(status, 2);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        save = Button(Strings.RemoteSave, SaveAndClose);
        var cancel = Button(Strings.RemoteCancel, () => { DialogResult = DialogResult.Cancel; Close(); });
        bottom.Controls.Add(save);
        bottom.Controls.Add(cancel);
        CancelButton = cancel;
        table.Controls.Add(bottom, 0, 8);
        table.SetColumnSpan(bottom, 2);
        Controls.Add(table);
        Reload();
    }

    private static Button Button(string title, Action action)
    {
        var button = new Button { Text = title, AutoSize = true };
        button.Click += (_, _) => action();
        return button;
    }

    private static void AddRow(TableLayoutPanel parent, int row, string title, Control field)
    {
        parent.Controls.Add(new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        parent.Controls.Add(field, 1, row);
    }

    private void Reload(Guid? selected = null)
    {
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            list.Items.AddRange(profiles.Cast<object>().ToArray());
            list.SelectedIndex = profiles.FindIndex(p => p.Id == selected);
        }
        finally { list.EndUpdate(); }
        ShowSelected();
    }

    private void ShowSelected()
    {
        var selected = list.SelectedItem as RemoteProfile;
        name.Text = selected?.Name ?? "";
        host.Text = selected?.Host ?? "";
        user.Text = selected?.User ?? "";
        port.Text = selected?.Port?.ToString(CultureInfo.InvariantCulture) ?? "";
        status.Text = "";
    }

    private RemoteProfile FromForm() => RemoteProfile.Create(name.Text.Trim(), host.Text.Trim(), user.Text.Trim(),
        port.Text.Trim(), (list.SelectedItem as RemoteProfile)?.Id);

    private void SaveAndClose()
    {
        if ((name.TextLength > 0 || host.TextLength > 0 || user.TextLength > 0 || port.TextLength > 0) && !TrySaveEditor())
        {
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    private void AddOrUpdate() => TrySaveEditor();

    private bool TrySaveEditor()
    {
        try
        {
            var profile = FromForm();
            var index = profiles.FindIndex(p => p.Id == profile.Id);
            if (index >= 0) profiles[index] = profile;
            else if (profiles.Count < 100) profiles.Add(profile);
            else throw new ArgumentException(Strings.RemoteProfileLimit);
            Reload(profile.Id);
            return true;
        }
        catch (ArgumentException e)
        {
            status.Text = e.Message;
            return false;
        }
    }

    private void Remove()
    {
        if (list.SelectedItem is not RemoteProfile profile) return;
        profiles.Remove(profile);
        Reload();
    }

    private async Task TestAsync()
    {
        test.Enabled = false;
        save.Enabled = false;
        try
        {
            var profile = FromForm();
            status.Text = Strings.RemoteConnecting;
            var metrics = await RemoteSsh.ReadAsync(profile, stopping.Token);
            if (!IsDisposed) status.Text = Strings.RemoteConnected + $" · CPU {metrics.Cpu:F1}%";
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (Exception e) when (e is ArgumentException or IOException or TimeoutException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            if (!IsDisposed) status.Text = e.Message;
        }
        finally
        {
            if (!IsDisposed) { test.Enabled = true; save.Enabled = true; }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            stopping.Cancel();
            stopping.Dispose();
        }
        base.Dispose(disposing);
    }
}
