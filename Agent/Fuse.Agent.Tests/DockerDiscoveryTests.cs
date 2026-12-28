using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Fuse.AgentProtocol;
using Xunit;

namespace Fuse.Agent.Tests;

public sealed class DockerDiscoveryTests
{
    private static string Row(int id = 1, string hint = "", string project = "shop", string service = "api") =>
        JsonSerializer.Serialize(new[] { id.ToString("x64"), "shop-api-1", "example.test:5000/api:2", project, service, hint });

    [Fact]
    public void CommandIsFixedAndDoesNotRequestUnfilteredMetadata()
    {
        var command = DockerDiscovery.Command();
        Assert.Equal("/usr/bin/docker", command.FileName);
        Assert.False(command.UseShellExecute);
        Assert.Equal(["--host", "unix:///var/run/docker.sock", "container", "ls", "--no-trunc",
            "--last", "51", "--filter", "status=running", "--filter", "label=io.fuse-inventory.discover=true", "--format"],
            command.ArgumentList.SkipLast(1));
        var format = command.ArgumentList.Last();
        Assert.Contains(".ID", format);
        Assert.Contains("io.fuse-inventory.instance-id", format);
        Assert.DoesNotContain(".Labels", format);
        Assert.DoesNotContain(".Command", format);
        Assert.DoesNotContain(".Mounts", format);
        Assert.DoesNotContain("DOCKER_HOST", command.Environment.Keys);
    }

    [Fact]
    public void InvalidHintsCannotBecomeAutomaticNameMatchesAndExtraFieldsDoNotEscape()
    {
        var id = Guid.NewGuid();
        var report = DockerDiscovery.Parse(string.Join('\n', Row(hint: id.ToString()), Row(2, "invalid hint"),
            Row(3, project: "bad\nvalue"), Row(4, project: "", service: ""), Row(), "malformed secret",
            Row(5)[..^1] + ",\"extra secret\"]"));
        Assert.True(report.IsValid());
        Assert.Equal("limited", report.Coverage);
        Assert.Equal(3, report.Items.Length);
        Assert.Equal(id, report.Items[0].InstanceId);
        Assert.True(report.Items[1].InvalidHint);
        Assert.Null(report.Items[1].InstanceId);
        Assert.Null(report.Items[2].Project);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(report));
        Assert.Equal("complete", DockerDiscovery.Parse("").Coverage);
    }

    [Fact]
    public void LargeReportsStayBoundedAlongsideExistingTelemetry()
    {
        var report = DockerDiscovery.Parse(string.Join('\n', Enumerable.Range(1, 80).Select(i => Row(i))));
        Assert.Equal(DockerReport.MaxItems, report.Items.Length);
        Assert.Equal("limited", report.Coverage);
        var path = new string('測', 255);
        var disks = Enumerable.Range(1, 62).Select(i => new DiskReading(i.ToString(), path, 10, 5)).ToList();
        var telemetry = new TelemetryReading(DateTimeOffset.UtcNow, 42, 44, 60, 30, disks, []);
        var bytes = new WorkerCheckIn("test", "server", "1", telemetry, null, null, report).Encode();
        Assert.True(bytes.Length < 96 * 1024);
        using var json = JsonDocument.Parse(bytes);
        Assert.Equal(42, json.RootElement.GetProperty("telemetry").GetProperty("cpuAveragePercent").GetDouble());
        Assert.Equal("limited", json.RootElement.GetProperty("docker").GetProperty("coverage").GetString());
    }

    [Theory]
    [InlineData("{}", "unavailable")]
    [InlineData("{\"coverage\":\"complete\",\"items\":[]}", "complete")]
    [InlineData("{\"coverage\":\"complete\",\"items\":[null]}", "unavailable")]
    [InlineData("bad", "unavailable")]
    public async Task WorkerReadsOneLocalReplyAndToleratesDisabledOrBrokenCollectors(string json, string expected)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".sock");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.Null(await DockerDiscovery.ReadAsync(path, timeout.Token));
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen(1);
        var read = DockerDiscovery.ReadAsync(path, timeout.Token);
        using (var connection = await socket.AcceptAsync(timeout.Token))
            await connection.SendAsync(Encoding.UTF8.GetBytes(json), SocketFlags.None, timeout.Token);
        Assert.Equal(expected, (await read)?.Coverage);
    }
}
