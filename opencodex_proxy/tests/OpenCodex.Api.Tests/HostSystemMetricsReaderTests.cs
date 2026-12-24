using System.Globalization;
using OpenCodex.Api.Services;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed class HostSystemMetricsReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"opencodex-host-metrics-{Guid.NewGuid():N}");

    [Fact]
    public void Read_ParsesHostMemoryFrequencyAndTopRssProcesses()
    {
        var procRoot = Path.Combine(_root, "proc");
        var sysRoot = Path.Combine(_root, "sys");
        Directory.CreateDirectory(procRoot);
        Directory.CreateDirectory(Path.Combine(sysRoot, "devices", "system", "cpu", "cpu0", "cpufreq"));
        Directory.CreateDirectory(Path.Combine(sysRoot, "devices", "system", "cpu", "cpu1", "cpufreq"));

        File.WriteAllText(Path.Combine(procRoot, "meminfo"), "MemTotal:       32768000 kB\nMemAvailable:   8192000 kB\n");
        File.WriteAllText(Path.Combine(procRoot, "cpuinfo"), "cpu MHz         : 3000.000\n");
        File.WriteAllText(Path.Combine(sysRoot, "devices", "system", "cpu", "cpu0", "cpufreq", "scaling_cur_freq"), "3400000\n");
        File.WriteAllText(Path.Combine(sysRoot, "devices", "system", "cpu", "cpu1", "cpufreq", "scaling_cur_freq"), "3200000\n");

        WriteProcess(procRoot, 7, "small", 128);
        WriteProcess(procRoot, 42, "largest", 1024);
        WriteProcess(procRoot, 99, "medium", 512);

        var snapshot = new HostSystemMetricsReader(procRoot, sysRoot).Read();

        Assert.Equal(32768000L * 1024, snapshot.Memory.TotalBytes);
        Assert.Equal(24576000L * 1024, snapshot.Memory.UsedBytes);
        Assert.Equal(75, snapshot.Memory.UsagePercent);
        Assert.Equal(3300000000d, snapshot.Cpu.CurrentFrequencyHz);
        Assert.Collection(
            snapshot.Processes,
            first =>
            {
                Assert.Equal(42, first.Pid);
                Assert.Equal("largest", first.Name);
                Assert.Equal(1024L * 1024, first.RssBytes);
                Assert.Equal(100, first.ShareOfTopProcessPercent);
            },
            second =>
            {
                Assert.Equal(99, second.Pid);
                Assert.Equal("medium", second.Name);
                Assert.Equal(50, second.ShareOfTopProcessPercent);
            },
            third => Assert.Equal(7, third.Pid));
    }

    [Fact]
    public void Read_WhenFrequencyFilesAreMissing_FallsBackToCpuInfo()
    {
        var procRoot = Path.Combine(_root, "proc");
        var sysRoot = Path.Combine(_root, "sys");
        Directory.CreateDirectory(procRoot);
        Directory.CreateDirectory(Path.Combine(sysRoot, "devices", "system", "cpu", "cpu0"));
        File.WriteAllText(Path.Combine(procRoot, "meminfo"), "MemTotal: 1000 kB\nMemAvailable: 500 kB\n");
        File.WriteAllText(Path.Combine(procRoot, "cpuinfo"), "cpu MHz         : 2250.500\n");

        var snapshot = new HostSystemMetricsReader(procRoot, sysRoot).Read();

        Assert.Equal(2250500000d, snapshot.Cpu.CurrentFrequencyHz);
    }

    private static void WriteProcess(string procRoot, int pid, string name, long rssKilobytes)
    {
        var directory = Path.Combine(procRoot, pid.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "status"), $"Name:\t{name}\nVmRSS:\t{rssKilobytes} kB\n");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
