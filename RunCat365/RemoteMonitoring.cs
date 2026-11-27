using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RunCat365;

internal sealed record RemoteProfile(Guid Id, string Name, string Host, string User, int? Port)
{
    public string[]? GpuUuids { get; init; }
    public bool AnimateWithGpu { get; init; }

    internal static RemoteProfile Create(string name, string host, string user, string port, Guid? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length > 60 || name.Any(char.IsControl))
            throw new ArgumentException("Use a short, single-line display name.");
        if (host.Length > 253 || !(
            Regex.IsMatch(host, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\z") ||
            (host.Contains(':') && IPAddress.TryParse(host, out _))))
            throw new ArgumentException("Enter an SSH alias, hostname or IP address (without @ or options).");
        if (user.Length > 64 || (user.Length > 0 && !Regex.IsMatch(user, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\z")))
            throw new ArgumentException("Enter the SSH username, or leave it blank to use SSH configuration.");
        int? parsedPort = null;
        if (port.Length > 0)
        {
            if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var p) || p is < 1 or > 65535)
                throw new ArgumentException("Port must be 1–65535.");
            parsedPort = p;
        }
        return new(id ?? Guid.NewGuid(), name, host, user, parsedPort);
    }
}

internal sealed class RemoteProfiles
{
    private sealed record State(RemoteProfile[] Items, Guid? Active);
    private readonly string path;
    internal IReadOnlyList<RemoteProfile> Items { get; private set; } = [];
    internal RemoteProfile? Active { get; private set; }
    internal string? LoadError { get; }

    internal RemoteProfiles(string? file = null)
    {
        path = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RunCat365", "ssh-profiles.json");
        try
        {
            if (!File.Exists(path)) return;
            if (new FileInfo(path).Length > 262144) throw new InvalidDataException("Invalid SSH profile size.");
            var state = JsonSerializer.Deserialize<State>(File.ReadAllText(path));
            if (state is null) return;
            var profiles = state.Items.Select(p => RemoteProfile.Create(p.Name, p.Host, p.User,
                p.Port?.ToString(CultureInfo.InvariantCulture) ?? "", p.Id) with
            {
                GpuUuids = p.GpuUuids?.Where(RemoteGpu.IsUuid).Distinct(StringComparer.OrdinalIgnoreCase).Take(128).ToArray(),
                AnimateWithGpu = p.AnimateWithGpu,
            }).ToArray();
            if (profiles.Length > 100 || profiles.Select(p => p.Id).Distinct().Count() != profiles.Length)
                throw new InvalidDataException("Invalid SSH profile list.");
            Items = profiles;
            Active = profiles.SingleOrDefault(p => p.Id == state.Active);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException or NullReferenceException)
        {
            LoadError = "Could not read saved SSH profiles. The original file was left unchanged.";
        }
    }

    internal void Save(IEnumerable<RemoteProfile> items, Guid? active)
    {
        if (LoadError is not null) throw new IOException(LoadError);
        var profiles = items.ToArray();
        if (profiles.Length > 100) throw new IOException("Save up to 100 SSH profiles.");
        var next = profiles.SingleOrDefault(p => p.Id == active);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new State(profiles, next?.Id)));
            File.Move(temporary, path, overwrite: true);
            Items = profiles;
            Active = next;
        }
        finally { File.Delete(temporary); }
    }
}

internal sealed record RemoteGpu(int Index, string Uuid, double Load, int UsedMiB, int TotalMiB)
{
    internal static bool IsUuid(string? value) => value is { Length: 40 } &&
        value.StartsWith("GPU-", StringComparison.OrdinalIgnoreCase) &&
        Guid.TryParseExact(value.AsSpan(4), "D", out _);
}

internal sealed record RemoteSnapshot(double Cpu, double Memory, double Disk, TimeSpan Uptime, IReadOnlyList<RemoteGpu> Gpus)
{
    internal IReadOnlyList<RemoteGpu> SelectedGpus(RemoteProfile profile) =>
        profile.GpuUuids is null
            ? Gpus
            : Gpus.Where(g => profile.GpuUuids.Contains(g.Uuid, StringComparer.OrdinalIgnoreCase)).ToArray();

    internal double? AnimationLoad(RemoteProfile profile)
    {
        if (!profile.AnimateWithGpu) return Cpu;
        var selected = SelectedGpus(profile);
        return selected.Count == 0 ? null : selected.Average(g => g.Load);
    }

    internal static RemoteSnapshot Parse(string output)
    {
        var read = new Dictionary<string, double>(StringComparer.Ordinal);
        var gpus = new List<RemoteGpu>();
        using var reader = new StringReader(output);
        while (reader.ReadLine() is string line)
        {
            if (!line.StartsWith("RC365 ", StringComparison.Ordinal)) continue;
            var split = line.Split(' ', 3);
            if (split.Length != 3) continue;
            if (split[1] == "GPU")
            {
                var gpu = split[2].Split(',', StringSplitOptions.TrimEntries);
                if (gpu.Length == 5 &&
                    int.TryParse(gpu[0], NumberStyles.None, CultureInfo.InvariantCulture, out var index) &&
                    RemoteGpu.IsUuid(gpu[1]) &&
                    Number(gpu[2], out var load) && load is >= 0 and <= 100 &&
                    int.TryParse(gpu[3], NumberStyles.None, CultureInfo.InvariantCulture, out var used) &&
                    int.TryParse(gpu[4], NumberStyles.None, CultureInfo.InvariantCulture, out var total) &&
                    total > 0 && used <= total && gpus.Count < 128 &&
                    gpus.All(g => !string.Equals(g.Uuid, gpu[1], StringComparison.OrdinalIgnoreCase) && g.Index != index))
                    gpus.Add(new(index, gpu[1], load, used, total));
            }
            else if (split[1] is "CPU" or "MEM" or "DISK" or "UP")
            {
                var max = split[1] == "UP" ? 3153600000d : 100d;
                if (!Number(split[2], out var val) || val < 0 || val > max || !read.TryAdd(split[1], val))
                    throw new InvalidDataException("Invalid SSH metrics returned by the host.");
            }
        }
        if (read.Count != 4) throw new InvalidDataException("The host did not return all required Linux metrics.");
        return new(read["CPU"], read["MEM"], read["DISK"], TimeSpan.FromSeconds(read["UP"]), gpus);
    }

    private static bool Number(string text, out double value) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value);
}

internal static class RemoteSsh
{
    // Only fixed, read-only commands; no settings or host-supplied text is interpolated.
    internal const string Probe = """
        set -eu
        awk '/^cpu / {print; exit}' /proc/stat | {
            read -r before
            sleep 1
            awk '/^cpu / {print; exit}' /proc/stat |
                awk -v before="$before" '{n=split(before,b); if(n<9 || NF<9) exit 1;
                    total=0; for(i=2;i<=9;i++) total+=($i-b[i]);
                    idle=$5-b[5]+$6-b[6];
                    if(total<=0 || idle<0 || idle>total) exit 1;
                    printf "RC365 CPU %.2f\n",100*(total-idle)/total}'
        }
        awk '/^MemTotal:/ {t=$2} /^MemAvailable:/ {a=$2; found=1}
             END {if(t>0&&found) printf "RC365 MEM %.2f\n",100*(t-a)/t; else exit 1}' /proc/meminfo
        df -Pk / | awk 'NR==2 {sub(/%$/,"",$5); print "RC365 DISK " $5}'
        awk '{print "RC365 UP " $1}' /proc/uptime
        if command -v nvidia-smi >/dev/null 2>&1; then
            timeout 4s nvidia-smi --query-gpu=index,uuid,utilization.gpu,memory.used,memory.total --format=csv,noheader,nounits 2>/dev/null |
                awk 'NF {print "RC365 GPU " $0}' || :
        fi
        """;

    internal static IReadOnlyList<string> Arguments(RemoteProfile profile)
    {
        var args = new List<string>
        {
            "-T", "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
            "-o", "ConnectTimeout=6", "-o", "ConnectionAttempts=1",
            "-o", "ClearAllForwardings=yes", "-o", "ForwardAgent=no",
            "-o", "ForwardX11=no", "-o", "PermitLocalCommand=no",
            "-o", "EscapeChar=none", "-o", "UpdateHostKeys=no", "-o", "ControlPath=none",
        };
        if (profile.Port is int port) args.AddRange(["-p", port.ToString(CultureInfo.InvariantCulture)]);
        args.Add("--");
        args.Add(profile.User.Length == 0 ? profile.Host : profile.User + "@" + profile.Host);
        args.Add("LC_ALL=C /bin/sh -s");
        return args;
    }

    internal static async Task<RemoteSnapshot> ReadAsync(RemoteProfile profile, CancellationToken cancellation, string? testConfig = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(13));
        var token = deadline.Token;
        token.ThrowIfCancellationRequested();
        var executable = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe")
            : "/usr/bin/ssh";
        if (!File.Exists(executable))
            throw new IOException("OpenSSH Client is not installed.");
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        if (testConfig is not null) { info.ArgumentList.Add("-F"); info.ArgumentList.Add(testConfig); }
        foreach (var arg in Arguments(profile)) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Could not start OpenSSH.");
        var stdout = ReadBounded(process.StandardOutput, token);
        var stderr = ReadBounded(process.StandardError, token);
        var output = Task.WhenAll(stdout, stderr);
        try
        {
            await process.StandardInput.WriteAsync((Probe + "\n").AsMemory(), token).ConfigureAwait(false);
            process.StandardInput.Close();
            await output.ConfigureAwait(false);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                var error = await stderr.ConfigureAwait(false);
                var detail = error.Contains("REMOTE HOST IDENTIFICATION HAS CHANGED", StringComparison.OrdinalIgnoreCase)
                    ? "SSH host key changed. Verify the server fingerprint before reconnecting."
                    : error.Contains("Host key verification failed", StringComparison.OrdinalIgnoreCase)
                    ? "SSH host key not trusted. Connect manually and verify its fingerprint."
                    : error.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
                    ? "SSH key authentication failed. Check your SSH configuration or ssh-agent."
                    : "SSH connection or Linux probe failed.";
                throw new IOException(detail);
            }
            return RemoteSnapshot.Parse(await stdout.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("SSH connection or sampling timed out.");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
            try { await output.ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    private static async Task<string> ReadBounded(StreamReader reader, CancellationToken token)
    {
        const int limit = 32768;
        var output = new StringBuilder();
        var buffer = new char[1024];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            if (output.Length < limit) output.Append(buffer, 0, Math.Min(count, limit - output.Length));
        }
        return output.ToString();
    }
}
