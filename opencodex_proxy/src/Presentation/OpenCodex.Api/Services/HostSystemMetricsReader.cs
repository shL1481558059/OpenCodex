using System.Globalization;
using System.Text.Json.Serialization;

namespace OpenCodex.Api.Services;

public interface IHostSystemMetricsReader
{
    HostSystemMetricsSnapshot Read();
}

public sealed record HostSystemMetricsSnapshot(
    [property: JsonPropertyName("scope")]
    string Scope,
    [property: JsonPropertyName("sampledAtUtc")]
    DateTimeOffset SampledAtUtc,
    [property: JsonPropertyName("memory")]
    HostMemoryMetrics Memory,
    [property: JsonPropertyName("cpu")]
    HostCpuMetrics Cpu,
    [property: JsonPropertyName("processes")]
    IReadOnlyList<HostProcessMetrics> Processes);

public sealed record HostMemoryMetrics(
    [property: JsonPropertyName("totalBytes")]
    long? TotalBytes,
    [property: JsonPropertyName("usedBytes")]
    long? UsedBytes,
    [property: JsonPropertyName("usagePercent")]
    double? UsagePercent);

public sealed record HostCpuMetrics(
    [property: JsonPropertyName("currentFrequencyHz")]
    double? CurrentFrequencyHz);

public sealed record HostProcessMetrics(
    [property: JsonPropertyName("pid")]
    int Pid,
    [property: JsonPropertyName("name")]
    string Name,
    [property: JsonPropertyName("rssBytes")]
    long RssBytes,
    [property: JsonPropertyName("shareOfTopProcessPercent")]
    double ShareOfTopProcessPercent);

/// <summary>
/// Reads the Linux host view mounted at /host/proc and /host/sys.
/// When those mounts are absent, it falls back to the current process environment,
/// which keeps local development useful while the snapshot scope makes the boundary explicit.
/// </summary>
public sealed class HostSystemMetricsReader : IHostSystemMetricsReader
{
    private readonly string _procRoot;
    private readonly string _sysRoot;
    private readonly string _scope;

    public HostSystemMetricsReader(string? procRoot = null, string? sysRoot = null)
    {
        _procRoot = procRoot ?? ResolveRoot("/host/proc", "/proc");
        _sysRoot = sysRoot ?? ResolveRoot("/host/sys", "/sys");
        _scope = _procRoot == "/host/proc" ? "host" : "local";
    }

    public HostSystemMetricsSnapshot Read()
    {
        var memory = ReadMemory();
        var processes = ReadProcesses();
        return new(
            _scope,
            DateTimeOffset.UtcNow,
            memory,
            new HostCpuMetrics(ReadCpuFrequency()),
            processes);
    }

    private HostMemoryMetrics ReadMemory()
    {
        var memInfoPath = Path.Combine(_procRoot, "meminfo");
        long? totalBytes = null;
        long? availableBytes = null;

        try
        {
            foreach (var line in File.ReadLines(memInfoPath))
            {
                if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
                {
                    totalBytes = ParseKilobytes(line);
                }
                else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                {
                    availableBytes = ParseKilobytes(line);
                }
            }
        }
        catch (IOException)
        {
            // The host can revoke a proc mount while a snapshot is being collected.
        }
        catch (UnauthorizedAccessException)
        {
            // Restricted containers may not expose all proc files.
        }

        var usedBytes = totalBytes is { } total && availableBytes is { } available
            ? (long?)Math.Max(0, total - available)
            : null;
        var usagePercent = totalBytes is > 0 && usedBytes is { } used
            ? (double?)Math.Round(used * 100d / totalBytes.Value, 1)
            : null;
        return new(totalBytes, usedBytes, usagePercent);
    }

    private IReadOnlyList<HostProcessMetrics> ReadProcesses()
    {
        var processes = new List<(int Pid, string Name, long RssBytes)>();
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(_procRoot))
            {
                var directoryName = Path.GetFileName(directory);
                if (!int.TryParse(directoryName, NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
                {
                    continue;
                }

                var status = ReadProcessStatus(Path.Combine(directory, "status"));
                if (status is { RssBytes: > 0 })
                {
                    processes.Add((pid, status.Value.Name, status.Value.RssBytes));
                }
            }
        }
        catch (IOException)
        {
            // Individual processes may disappear while /proc is enumerated.
        }
        catch (UnauthorizedAccessException)
        {
            // Restricted containers may expose only a subset of process status files.
        }

        var top = processes
            .OrderByDescending(item => item.RssBytes)
            .ThenBy(item => item.Pid)
            .Take(5)
            .ToArray();
        var topBytes = top.FirstOrDefault().RssBytes;
        return top
            .Select(item => new HostProcessMetrics(
                item.Pid,
                item.Name,
                item.RssBytes,
                topBytes > 0 ? Math.Round(item.RssBytes * 100d / topBytes, 1) : 0))
            .ToArray();
    }

    private static (string Name, long RssBytes)? ReadProcessStatus(string path)
    {
        try
        {
            string? name = null;
            long? rssBytes = null;
            foreach (var line in File.ReadLines(path))
            {
                if (line.StartsWith("Name:", StringComparison.Ordinal))
                {
                    name = line["Name:".Length..].Trim();
                }
                else if (line.StartsWith("VmRSS:", StringComparison.Ordinal))
                {
                    rssBytes = ParseKilobytes(line);
                }

                if (name is not null && rssBytes is not null)
                {
                    return (name, rssBytes.Value);
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return null;
    }

    private double? ReadCpuFrequency()
    {
        var frequencies = new List<double>();
        var cpuRoot = Path.Combine(_sysRoot, "devices", "system", "cpu");
        try
        {
            foreach (var cpuDirectory in Directory.EnumerateDirectories(cpuRoot, "cpu*"))
            {
                var name = Path.GetFileName(cpuDirectory);
                if (name.Length <= 3 || !int.TryParse(name[3..], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                {
                    continue;
                }

                var path = Path.Combine(cpuDirectory, "cpufreq", "scaling_cur_freq");
                if (TryReadDouble(path, out var kilohertz))
                {
                    frequencies.Add(kilohertz * 1000d);
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        if (frequencies.Count > 0)
        {
            return Math.Round(frequencies.Average(), 0);
        }

        // Some hosts expose the current value through /proc/cpuinfo only.
        var cpuInfoPath = Path.Combine(_procRoot, "cpuinfo");
        try
        {
            foreach (var line in File.ReadLines(cpuInfoPath))
            {
                if (!line.StartsWith("cpu MHz", StringComparison.Ordinal) || !TryReadDoubleAfterColon(line, out var megahertz))
                {
                    continue;
                }

                frequencies.Add(megahertz * 1_000_000d);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return frequencies.Count > 0 ? Math.Round(frequencies.Average(), 0) : null;
    }

    private static string ResolveRoot(string preferred, string fallback)
    {
        return File.Exists(Path.Combine(preferred, "meminfo")) ? preferred : fallback;
    }

    private static long? ParseKilobytes(string line)
    {
        var value = line[(line.IndexOf(':') + 1)..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kilobytes)
            ? kilobytes * 1024
            : null;
    }

    private static bool TryReadDouble(string path, out double value)
    {
        value = 0;
        try
        {
            return double.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryReadDoubleAfterColon(string line, out double value)
    {
        value = 0;
        var separator = line.IndexOf(':');
        return separator >= 0
            && double.TryParse(line[(separator + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
