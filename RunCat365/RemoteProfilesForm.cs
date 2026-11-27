using System.Globalization;

namespace RunCat365;

internal static class RemoteText
{
    internal static string Pick(string zh, string en) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? zh : en;
}

internal sealed class RemoteProfilesForm : Form
{
    private readonly ListBox list = new() { Dock = DockStyle.Fill, DisplayMember = nameof(RemoteProfile.Name) };
    private readonly TextBox name = new() { Dock = DockStyle.Fill, MaxLength = 60 };
    private readonly TextBox host = new() { Dock = DockStyle.Fill, MaxLength = 253 };
    private readonly TextBox user = new() { Dock = DockStyle.Fill, MaxLength = 64 };
    private readonly TextBox port = new() { Dock = DockStyle.Fill, MaxLength = 5 };
    private readonly CheckBox allGpus = new() { AutoSize = true };
    private readonly CheckBox animateWithGpu = new() { AutoSize = true };
    private readonly CheckedListBox gpuList = new() { Dock = DockStyle.Fill, CheckOnClick = true, Height = 104 };
    private readonly Dictionary<(string Host, string User, int? Port), IReadOnlyList<RemoteGpu>> detected = new();
    private bool binding;
    private int targetRevision;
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
        Text = T("管理 SSH 服务器", "Manage SSH servers");
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(520, 480);
        ClientSize = new Size(630, 650);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12), ColumnCount = 2, RowCount = 12,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (var i = 1; i < 12; i++) table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        table.Controls.Add(list, 0, 0);
        table.SetColumnSpan(list, 2);
        list.SelectedIndexChanged += (_, _) => ShowSelected();
        AddRow(table, 1, T("显示名称", "Display name"), name);
        AddRow(table, 2, T("SSH 别名 / 主机", "SSH alias / host"), host);
        AddRow(table, 3, T("SSH 用户名", "SSH user"), user);
        AddRow(table, 4, T("端口（可选）", "Port (optional)"), port);

        allGpus.Text = T("显示全部 GPU", "Show all GPUs");
        animateWithGpu.Text = T("用远端 GPU 驱动动画（所选卡平均利用率）", "Animate using average selected GPU utilization");
        allGpus.CheckedChanged += (_, _) => gpuList.Enabled = !allGpus.Checked;
        var gpuOptions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        gpuOptions.Controls.Add(allGpus);
        gpuOptions.Controls.Add(animateWithGpu);
        table.Controls.Add(gpuOptions, 1, 5);
        table.Controls.Add(new Label
        {
            Text = T("关注的 GPU", "Watched GPUs"), AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Left,
        }, 0, 6);
        table.Controls.Add(gpuList, 1, 6);
        var gpuHint = new Label
        {
            AutoSize = true, MaximumSize = new Size(460, 0),
            Text = T("先测试连接读取卡列表，再取消「显示全部 GPU」并勾选。", "Test the connection to list cards, then turn off Show all GPUs and choose cards."),
        };
        table.Controls.Add(gpuHint, 1, 7);
        foreach (var field in new[] { host, user, port })
            field.TextChanged += (_, _) => TargetEdited();

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        buttons.Controls.Add(Button(T("新增", "New"), () => { list.ClearSelected(); ShowSelected(); name.Focus(); }));
        buttons.Controls.Add(Button(T("添加 / 更新", "Add / update"), AddOrUpdate));
        buttons.Controls.Add(Button(T("移除", "Remove"), Remove));
        test = Button(T("测试连接", "Test connection"), () => _ = TestAsync());
        buttons.Controls.Add(test);
        table.Controls.Add(buttons, 0, 8);
        table.SetColumnSpan(buttons, 2);

        var help = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Text = T("可留空用户名和端口以使用 SSH 配置。首次连接请在终端核对主机指纹，并配置密钥或 ssh-agent。",
                "Leave user and port blank to use SSH config. Verify a new host's fingerprint in a terminal and set up a key or ssh-agent."),
        };
        table.Controls.Add(help, 0, 9);
        table.SetColumnSpan(help, 2);
        table.Controls.Add(status, 0, 10);
        table.SetColumnSpan(status, 2);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        save = Button(T("保存配置", "Save profiles"), SaveAndClose);
        var cancel = Button(T("取消", "Cancel"), () => { DialogResult = DialogResult.Cancel; Close(); });
        bottom.Controls.Add(save);
        bottom.Controls.Add(cancel);
        CancelButton = cancel;
        table.Controls.Add(bottom, 0, 11);
        table.SetColumnSpan(bottom, 2);
        Controls.Add(table);
        Reload();
    }

    private static string T(string zh, string en) => RemoteText.Pick(zh, en);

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

    private sealed record GpuOption(string Uuid, string Label)
    {
        public override string ToString() => Label;
    }

    private static (string Host, string User, int? Port) Target(RemoteProfile profile) =>
        (profile.Host.ToUpperInvariant(), profile.User, profile.Port);

    private void ShowSelected()
    {
        var selected = list.SelectedItem as RemoteProfile;
        binding = true;
        targetRevision++;
        try
        {
            name.Text = selected?.Name ?? "";
            host.Text = selected?.Host ?? "";
            user.Text = selected?.User ?? "";
            port.Text = selected?.Port?.ToString(CultureInfo.InvariantCulture) ?? "";
            animateWithGpu.Checked = selected?.AnimateWithGpu == true;
            var cards = selected is null ? null : detected.GetValueOrDefault(Target(selected));
            ShowCards(cards ?? [], selected?.GpuUuids);
            status.Text = "";
        }
        finally { binding = false; }
    }

    private void TargetEdited()
    {
        if (binding) return;
        targetRevision++;
        ShowCards([], null);
        status.Text = "";
    }

    private void ShowCards(IReadOnlyList<RemoteGpu> cards, string[]? selected)
    {
        gpuList.Items.Clear();
        allGpus.Checked = selected is null;
        foreach (var gpu in cards.OrderBy(gpu => gpu.Index))
        {
            var label = $"GPU {gpu.Index} · {gpu.TotalMiB} MiB · {gpu.Uuid}";
            gpuList.Items.Add(new GpuOption(gpu.Uuid, label),
                selected?.Contains(gpu.Uuid, StringComparer.OrdinalIgnoreCase) == true);
        }
        if (selected is not null)
        {
            foreach (var uuid in selected)
            {
                if (cards.Any(card => string.Equals(card.Uuid, uuid, StringComparison.OrdinalIgnoreCase))) continue;
                gpuList.Items.Add(new GpuOption(uuid, T("尚未检测到", "Not detected") + $" · {uuid}"), true);
            }
        }
        gpuList.Enabled = !allGpus.Checked;
    }

    private RemoteProfile FromForm(bool validateSelection = true)
    {
        var profile = RemoteProfile.Create(name.Text.Trim(), host.Text.Trim(), user.Text.Trim(),
            port.Text.Trim(), (list.SelectedItem as RemoteProfile)?.Id);
        var selected = allGpus.Checked ? null
            : gpuList.CheckedItems.Cast<GpuOption>().Select(option => option.Uuid).ToArray();
        if (validateSelection && selected is { Length: 0 })
            throw new ArgumentException(T("请至少勾选一张 GPU，或启用「显示全部 GPU」。",
                "Choose at least one GPU, or enable Show all GPUs."));
        return profile with { GpuUuids = selected, AnimateWithGpu = animateWithGpu.Checked };
    }

    private void SaveAndClose()
    {
        if ((name.TextLength > 0 || host.TextLength > 0 || user.TextLength > 0 || port.TextLength > 0) && !TrySaveEditor())
            return;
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
            else throw new ArgumentException("Save up to 100 SSH profiles.");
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
        var revision = targetRevision;
        try
        {
            var profile = FromForm(validateSelection: false);
            status.Text = T("正在连接…", "Connecting…");
            var metrics = await RemoteSsh.ReadAsync(profile, stopping.Token);
            if (IsDisposed || revision != targetRevision) return;
            detected[Target(profile)] = metrics.Gpus;
            ShowCards(metrics.Gpus, FromForm(validateSelection: false).GpuUuids);
            status.Text = T("连接成功", "Connected") + $" · CPU {metrics.Cpu:F1}% · GPU {metrics.Gpus.Count}";
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (Exception e) when (e is ArgumentException or IOException or TimeoutException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            if (!IsDisposed && revision == targetRevision) status.Text = e.Message;
        }
        finally
        {
            if (!IsDisposed) { test.Enabled = true; save.Enabled = true; }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed) { closed = true; stopping.Cancel(); stopping.Dispose(); }
        base.Dispose(disposing);
    }
}
