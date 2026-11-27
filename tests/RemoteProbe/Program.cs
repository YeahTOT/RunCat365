using RunCat365;
using RunCat365.Properties;
using System.Globalization;

static void Require(bool result)
{
    if (!result) throw new Exception("Assertion failed");
}

Strings.Culture = CultureInfo.GetCultureInfo("zh-CN");
Require(Strings.RemoteOffline == "离线");
Strings.Culture = CultureInfo.GetCultureInfo("en-US");
Require(Strings.RemoteOffline == "Offline");
Strings.Culture = null;

var sample = """
    A noisy remote login banner
    RC365 CPU 25.5
    RC365 MEM 50.0
    RC365 DISK 65
    RC365 UP 65000.23
    RC365 GPU 80, 200, 1600
    """;
var parsed = RemoteSnapshot.Parse(sample);
Require(parsed.Cpu == 25.5 && parsed.Memory == 50 && parsed.Disk == 65 && parsed.Uptime.TotalSeconds > 65000);
Require(parsed.Gpus.Single() == new RemoteGpu(80, 200, 1600));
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
Require(RemoteSsh.Arguments(alias).Contains("UpdateHostKeys=no"));
Require(RemoteSsh.Arguments(alias).Contains("ForwardAgent=no"));
Require(RemoteSnapshot.Parse(sample.Replace("80, 200, 1600", "80, 2000, 1600")).Gpus.Count == 0);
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
    again.Save([alias], null);
    Require(new RemoteProfiles(path).Active is null);
    File.WriteAllText(path, "{ invalid payload");
    var corrupt = new RemoteProfiles(path);
    Require(corrupt.Items.Count == 0 && corrupt.Active is null && corrupt.LoadError is not null);
    try
    {
        corrupt.Save([alias], alias.Id);
        throw new Exception("Overwrote a malformed profile file");
    }
    catch (IOException)
    {
        Require(File.ReadAllText(path) == "{ invalid payload");
    }
}
finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }

if (args.Length == 1 && args[0] == "--print-probe")
    Console.Write(RemoteSsh.Probe);
else if (args.Length == 4 && args[0] == "--test-ssh")
{
    var host = RemoteProfile.Create("Integration fixture", args[1], "", args[2]);
    var metrics = await RemoteSsh.ReadAsync(host, CancellationToken.None, args[3]);
    Require(metrics is { Cpu: >= 0 and <= 100, Memory: >= 0 and <= 100, Disk: >= 0 and <= 100 });
    Console.WriteLine("OpenSSH integration passed");
}
else Console.WriteLine("Remote telemetry and profile tests passed");
