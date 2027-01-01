using System.Text;
using System.Text.Json;
using Fuse.Core.Areas.PostgreSqlIntegration;
using Fuse.Core.Areas.RabbitMqIntegration;
using Fuse.Core.Areas.SecretProvider;
using Fuse.Core.Models;
using Npgsql;

namespace Fuse.Core.Areas.IntegrationReviews;

public interface IClientActivityReader
{
    Task<ClientActivity> ReadAsync(Snapshot snapshot, ReviewSource source, CancellationToken ct);
}

/// <summary>Read bounded metadata only. Never select SQL text or fetch messages.</summary>
public sealed class ClientActivityReader(IHttpClientFactory clients, IntegrationPasswords passwords) : IClientActivityReader
{
    private const int Limit = 500;
    public async Task<ClientActivity> ReadAsync(Snapshot snapshot, ReviewSource source, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            if (source.Provider == "postgresql" && snapshot.PostgreSqlIntegrations.FirstOrDefault(x => x.Id == source.Id) is {} db)
            {
                var resolved = await IntegrationPasswords.ForUse(db, passwords, deadline.Token);
                if (resolved.Value is {} connection) return await Sessions(connection, deadline.Token);
            }
            if (source.Provider == "rabbitmq" && snapshot.RabbitMqIntegrations.FirstOrDefault(x => x.Id == source.Id) is {} broker)
            {
                var resolved = await IntegrationPasswords.ForUse(broker, passwords, deadline.Token);
                if (resolved.Value is {} connection) return await Consumers(connection, deadline.Token);
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested && (e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized }
            or PostgresException { SqlState: "42501" or "28P01" or "28000" }))
        {
            return new("denied", []);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Activity is optional. A timeout or malformed response must not hide
            // the separate successful role or queue listing.
        }
        ct.ThrowIfCancellationRequested();
        return new("unavailable", []);
    }

    private static async Task<ClientActivity> Sessions(Models.PostgreSqlIntegration db, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(PostgreSqlConnectionSettings.Build(db.Endpoint, db.Username, db.Password));
        await connection.OpenAsync(ct);
        // Other roles' sessions can expose the login and application name while
        // hiding backend_type. Exclude known background workers without requiring
        // extra access to pg_stat_activity.
        await using var command = new NpgsqlCommand("""
            SELECT usename, COALESCE(application_name, '')
            FROM pg_catalog.pg_stat_activity
            WHERE datname = current_database() AND pid <> pg_backend_pid()
              AND (backend_type = 'client backend' OR backend_type IS NULL)
              AND usename IS NOT NULL
            ORDER BY pid LIMIT 501
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<ClientSignal>();
        while (await reader.ReadAsync(ct))
        {
            if (rows.Count == Limit) return new("limited", rows);
            var name = reader.GetString(1);
            // A name clipped to 63 bytes may end up three bytes shorter when
            // the next UTF-8 code point does not fit. Never match that prefix.
            // An unnamed or reserved client is still using the login. It can
            // rule out exclusive use even though it cannot suggest an app.
            var unknown = name == PostgreSqlConnectionSettings.InspectionName || Encoding.UTF8.GetByteCount(name) >= 60;
            rows.Add(new(reader.GetString(0), unknown ? "" : name));
        }
        return new("visible", rows);
    }

    private async Task<ClientActivity> Consumers(Models.RabbitMqIntegration broker, CancellationToken ct)
    {
        var inspector = new RabbitMqInspector(clients);
        var vhost = Uri.EscapeDataString(broker.VirtualHost);
        Task<JsonElement> Fetch(string path) => inspector.Get(broker.Endpoint, broker.Username, broker.Password, path, ct);
        var consumers = await Fetch($"consumers/{vhost}?columns=queue.name,queue.vhost,channel_details.connection_name,active");
        if (consumers.GetArrayLength() == 0) return new("visible", []);
        var connections = await Fetch($"vhosts/{vhost}/connections?columns=name,vhost,client_properties.connection_name");
        return MatchConsumers(broker.VirtualHost, consumers, connections);
    }

    public static ClientActivity MatchConsumers(string vhost, JsonElement consumers, JsonElement connections)
    {
        static string Text(JsonElement row, string key) =>
            row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var limited = consumers.GetArrayLength() > Limit || connections.GetArrayLength() > Limit;
        foreach (var row in connections.EnumerateArray().Take(Limit))
        {
            var key = Text(row, "name");
            if (Text(row, "vhost") != vhost || key.Length == 0) { limited = true; continue; }
            var name = row.TryGetProperty("client_properties", out var properties) && properties.ValueKind == JsonValueKind.Object
                ? Text(properties, "connection_name") : "";
            if (!names.TryAdd(key, name.Length <= 256 ? name : "")) names[key] = "";
        }
        var signals = new List<ClientSignal>();
        foreach (var row in consumers.EnumerateArray().Take(Limit))
        {
            if (!row.TryGetProperty("active", out var active) || active.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                // Unknown activity cannot establish that a queue has only one consumer.
                limited = true;
                continue;
            }
            if (active.ValueKind == JsonValueKind.False) continue;
            var queue = row.GetProperty("queue");
            if (Text(queue, "vhost") != vhost || Text(queue, "name").Length == 0) { limited = true; continue; }
            var connection = Text(row.GetProperty("channel_details"), "connection_name");
            signals.Add(new(Text(queue, "name"), names.GetValueOrDefault(connection) ?? ""));
        }
        return new(limited ? "limited" : "visible", signals);
    }
}
