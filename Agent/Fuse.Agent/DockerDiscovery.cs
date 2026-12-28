using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Fuse.AgentProtocol;

namespace Fuse.Agent;

/// <summary>
/// The ordinary reporting worker can only request a fixed, allowlisted snapshot.
/// A separately enabled, socket-activated process runs the Docker CLI without
/// access to node credentials or to the Fuse server. It accepts no arguments from the socket.
/// </summary>
internal static class DockerDiscovery
{
    internal const string SocketPath = "/run/fuse-agent-docker.sock";
    private const int MaximumBytes = 96 * 1024;

    private const string Format = """
        [{{json .ID}},{{json .Names}},{{json .Image}},{{json (.Label "com.docker.compose.project")}},{{json (.Label "com.docker.compose.service")}},{{json (.Label "io.fuse-inventory.instance-id")}}]
        """;

    internal static ProcessStartInfo Command()
    {
        var command = new ProcessStartInfo("/usr/bin/docker")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList =
            {
                "--host", "unix:///var/run/docker.sock", "container", "ls", "--no-trunc",
                // Read one extra matching row to distinguish an exact fit from a partial listing.
                "--last", (DockerReport.MaxItems + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--filter", "status=running", "--filter", "label=io.fuse-inventory.discover=true",
                "--format", Format
            }
        };
        command.Environment.Clear();
        command.Environment["HOME"] = "/nonexistent";
        command.Environment["PATH"] = "/usr/bin:/bin";
        return command;
    }

    internal static async Task<int> CollectAsync(CancellationToken ct)
    {
        var report = new DockerReport("unavailable", []);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var process = Process.Start(Command()) ?? throw new IOException();
            try
            {
                // Drain stderr but never pass through daemon errors, endpoints or CLI config.
                var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                var bytes = await ReadBoundedAsync(process.StandardOutput.BaseStream, timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                await errors;
                if (process.ExitCode == 0) report = Parse(Encoding.UTF8.GetString(bytes));
            }
            finally
            {
                if (!process.HasExited) process.Kill();
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is IOException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException or InvalidDataException)
        {
            // An unavailable engine is different from a successful inspection of an empty host.
        }
        if (report.Coverage == "unavailable")
            Console.Error.WriteLine("Docker inspection unavailable. Check the local CLI and socket permissions.");
        await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), report, AgentConnection.Json, ct);
        return report.Coverage == "unavailable" ? 1 : 0;
    }

    internal static DockerReport Parse(string text)
    {
        var workloads = new List<DockerWorkload>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var limited = false;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (workloads.Count == DockerReport.MaxItems) { limited = true; break; }
            string[]? fields;
            try { fields = JsonSerializer.Deserialize<string[]>(line); }
            catch (JsonException) { limited = true; continue; }
            if (fields is not [var id, var name, var image, var project, var service, var hint] || hint is null)
            { limited = true; continue; }

            var hasId = Guid.TryParseExact(hint, "D", out var instanceId) && instanceId != Guid.Empty;
            var item = new DockerWorkload(id, name, image, EmptyToNull(project), EmptyToNull(service),
                hasId ? instanceId : null, hint.Length > 0 && !hasId);
            if (!item.IsValid() || !ids.Add(id)) { limited = true; continue; }
            workloads.Add(item);
        }
        return new(limited ? "limited" : "complete", workloads.OrderBy(w => w.Name, StringComparer.Ordinal).ToArray());

        static string? EmptyToNull(string? input) => string.IsNullOrEmpty(input) ? null : input;
    }

    internal static async Task<DockerReport?> ReadAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), timeout.Token);
            await using var stream = new NetworkStream(socket);
            var bytes = await ReadBoundedAsync(stream, timeout.Token);
            var report = JsonSerializer.Deserialize<DockerReport>(bytes, AgentConnection.Json);
            if (report?.IsValid() == true) return report;
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is IOException or SocketException or JsonException
            or InvalidDataException or UnauthorizedAccessException or OperationCanceledException or ArgumentException)
        {
            // Optional discovery failures must not interrupt host telemetry or update checks.
        }
        return new("unavailable", []);
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream input, CancellationToken ct)
    {
        var buffer = new byte[MaximumBytes + 1];
        var offset = 0;
        while (offset < buffer.Length)
        {
            var size = await input.ReadAsync(buffer.AsMemory(offset), ct);
            if (size == 0) return buffer[..offset];
            offset += size;
        }
        throw new InvalidDataException("Docker report exceeds the local size limit.");
    }
}
