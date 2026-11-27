using RunCat365;

static void Require(bool result)
{
    if (!result) throw new Exception("Assertion failed");
}

var sample = """
    A noisy remote login banner
    RC365 CPU 25.5
    RC365 MEM 50.0
    RC365 DISK 65
    RC365 UP 65000.23
    RC365 GPU 3, GPU-11111111-1111-1111-1111-111111111111, 80, 200, 1600
    RC365 GPU 7, GPU-22222222-2222-2222-2222-222222222222, 95, 400, 1600
    """;
var parsed = RemoteSnapshot.Parse(sample);
Require(parsed.Cpu == 25.5 && parsed.Memory == 50 && parsed.Disk == 65 && parsed.Uptime.TotalSeconds > 65000);
var card = new RemoteGpu(3, "GPU-11111111-1111-1111-1111-111111111111", 80, 200, 1600);
Require(parsed.Gpus.First() == card);
var filtered = RemoteProfile.Create("GPU selection", "server", "", "") with { GpuUuids = [card.Uuid], AnimateWithGpu = true };
Require(parsed.SelectedGpus(filtered).Single() == card);
Require(parsed.AnimationLoad(filtered) == 80);
Require(parsed.AnimationLoad(filtered with { GpuUuids = ["GPU-33333333-3333-3333-3333-333333333333"] }) is null);
Require(parsed.AnimationLoad(filtered with { AnimateWithGpu = false }) == 25.5);
Require(parsed.SelectedGpus(filtered with { GpuUuids = null }).Count == 2);
Require(parsed.AnimationLoad(filtered with { GpuUuids = null }) == 87.5);
var idle = RemoteSnapshot.Parse(sample.Replace("95, 400", "0, 400"));
Require(idle.AnimationLoad(filtered with { GpuUuids = [card.Uuid, "GPU-22222222-2222-2222-2222-222222222222"] }) == 40);
Require(parsed.AnimationLoad(filtered with { GpuUuids = [card.Uuid, "GPU-33333333-3333-3333-3333-333333333333"] }) == 80);
Require(parsed.SelectedGpus(filtered).Single().Index == 3);
var reordered = RemoteSnapshot.Parse(sample.Replace("GPU 3,", "GPU 9,"));
Require(reordered.SelectedGpus(filtered).Single().Index == 9);
Require(reordered.AnimationLoad(filtered) == 80);
Require(RemoteSnapshot.Parse(sample.Replace("RC365 GPU", "ignored")).Gpus.Count == 0);
foreach (var bad in new[] { sample.Replace("25.5", "NaN"), sample.Replace("25.5", "900"), sample.Replace("RC365 CPU", "CPU"), sample + "\nRC365 CPU 30" })
{
    try { RemoteSnapshot.Parse(bad); throw new Exception("Accepted malformed telemetry"); }
    catch (InvalidDataException) { }
}
var alias = RemoteProfile.Create("Ubuntu", "my-box", "", "");
Require(RemoteSsh.Arguments(alias).Last() == "LC_ALL=C /bin/sh -s");
Require(!RemoteSsh.Arguments(alias).Contains("-p"));
Require(RemoteSsh.Arguments(alias).Contains("StrictHostKeyChecking=yes"));
Require(RemoteSsh.Arguments(alias).Contains("ClearAllForwardings=yes"));
var direct = RemoteProfile.Create("Data", "192.0.2.10", "ubuntu", "2222");
Require(RemoteSsh.Arguments(direct).Contains("ubuntu@192.0.2.10"));
Require(RemoteSsh.Arguments(direct).Contains("2222"));
foreach (var host in new[] { "-oProxyCommand=x", "user@host", "host; whoami", "foo bar", "host\n" })
{
    try { RemoteProfile.Create("bad", host, "", ""); throw new Exception("Accepted invalid SSH target"); }
    catch (ArgumentException) { }
}
var path = Path.Combine(Path.GetTempPath(), "runcat-test-" + Guid.NewGuid().ToString("N"), "profiles.json");
try
{
    var store = new RemoteProfiles(path);
    store.Save([alias, direct], direct.Id);
    var again = new RemoteProfiles(path);
    Require(again.Items.SequenceEqual(new[] { alias, direct }));
    Require(again.Active == direct);
    again.Save([filtered], filtered.Id);
    var selected = new RemoteProfiles(path).Active!;
    Require(selected.GpuUuids!.SequenceEqual([card.Uuid]) && selected.AnimateWithGpu);
    again.Save([alias], null);
    Require(new RemoteProfiles(path).Active is null);
}
finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }

if (args.Length == 1 && args[0] == "--print-probe")
    Console.Write(RemoteSsh.Probe);
else if (args.Length == 4 && args[0] == "--test-ssh")
{
    var host = RemoteProfile.Create("Integration fixture", args[1], "", args[2]);
    var metrics = await RemoteSsh.ReadAsync(host, CancellationToken.None, args[3]);
    Require(metrics is { Cpu: >= 0 and <= 100, Memory: >= 0 and <= 100, Disk: >= 0 and <= 100 });
    if (Environment.GetEnvironmentVariable("RUNCAT_TEST_GPU_SAMPLE") == "1")
    {
        var onlyOne = host with { GpuUuids = [card.Uuid], AnimateWithGpu = true };
        Require(metrics.Gpus.Count == 2 && metrics.SelectedGpus(onlyOne).Single().Index == 3);
        Require(metrics.AnimationLoad(onlyOne) == 80);
        Require(metrics.AnimationLoad(onlyOne with { GpuUuids = null }) == 87.5);
    }
    Console.WriteLine("OpenSSH integration passed");
}
else Console.WriteLine("Remote telemetry and profile tests passed");
