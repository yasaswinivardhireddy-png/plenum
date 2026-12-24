using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using Plenum.Contracts;

namespace Plenum.Data;

/// <summary>The current state of a zone, and since when it has been uncomfortable.</summary>
public sealed record ZoneState
{
    [BsonId]
    public required string Id { get; init; }
    public required string TenantId { get; init; }
    public required int ZoneId { get; init; }
    public required DateTimeOffset At { get; init; }
    public required Reading Latest { get; init; }
    public DateTimeOffset? WarmSince { get; init; }
    public DateTimeOffset? ColdSince { get; init; }
    public bool Offline { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    public static string Key(string tenantId, int zoneId) => $"{tenantId}/{zoneId}";
}

/// <summary>A controller that a gateway has found, assigned to a zone or not.</summary>
public sealed record FoundController
{
    [BsonId]
    public required string Id { get; init; }
    public required string TenantId { get; init; }
    public required string GatewayId { get; init; }
    public required ControllerInfo Info { get; init; }
    public required DateTimeOffset SeenAt { get; init; }
}

public sealed record GatewayState
{
    [BsonId]
    public required string Id { get; init; }
    public required string TenantId { get; init; }
    public required DateTimeOffset LastSeen { get; init; }
}

/// <summary>
/// Documents that change with every message: MongoDB, or Azure DocumentDB, which speaks the same protocol.
/// Every read takes the tenant as its first argument, so that a query across tenants cannot be written by accident.
/// </summary>
public sealed class StateStore
{
    private readonly IMongoCollection<ZoneState> zones;
    private readonly IMongoCollection<FoundController> controllers;
    private readonly IMongoCollection<GatewayState> gateways;

    static StateStore() => BsonSerializer.TryRegisterSerializer(new DateTimeOffsetSerializer(BsonType.DateTime));

    public StateStore(IMongoDatabase database)
    {
        zones = database.GetCollection<ZoneState>("zones");
        controllers = database.GetCollection<FoundController>("controllers");
        gateways = database.GetCollection<GatewayState>("gateways");
    }

    public async Task CreateIndexesAsync(CancellationToken stop)
    {
        var zoneKeys = Builders<ZoneState>.IndexKeys;
        await zones.Indexes.CreateManyAsync(
        [
            new(zoneKeys.Ascending(zone => zone.TenantId).Ascending(zone => zone.UpdatedAt)),
            new(zoneKeys.Ascending(zone => zone.At)),
        ], stop);
        await controllers.Indexes.CreateOneAsync(
            new CreateIndexModel<FoundController>(Builders<FoundController>.IndexKeys.Ascending(found => found.TenantId)), cancellationToken: stop);
        await gateways.Indexes.CreateOneAsync(
            new CreateIndexModel<GatewayState>(Builders<GatewayState>.IndexKeys.Ascending(gateway => gateway.TenantId)), cancellationToken: stop);
    }

    public async Task<IReadOnlyList<ZoneState>> ZonesAsync(string tenantId, IEnumerable<int> zoneIds, CancellationToken stop)
    {
        var keys = zoneIds.Select(zoneId => ZoneState.Key(tenantId, zoneId)).ToList();
        return await zones.Find(zone => keys.Contains(zone.Id)).ToListAsync(stop);
    }

    public async Task<IReadOnlyList<ZoneState>> ZonesChangedSinceAsync(string tenantId, DateTimeOffset since, CancellationToken stop) =>
        await zones.Find(zone => zone.TenantId == tenantId && zone.UpdatedAt > since).ToListAsync(stop);

    /// <summary>Zones of all tenants without a reading since the given time that are not marked as offline yet.</summary>
    public async Task<IReadOnlyList<ZoneState>> SilentZonesAsync(DateTimeOffset since, CancellationToken stop) =>
        await zones.Find(zone => zone.At < since && !zone.Offline).Limit(1000).ToListAsync(stop);

    /// <summary>Saves states, but never replaces a newer one with an older one.</summary>
    public async Task SaveZonesAsync(IReadOnlyCollection<ZoneState> states, CancellationToken stop)
    {
        if (states.Count == 0) return;
        var writes = states.Select(state => new ReplaceOneModel<ZoneState>(
            Builders<ZoneState>.Filter.Where(zone => zone.Id == state.Id && zone.At <= state.At), state) { IsUpsert = true });
        await IgnoringNewerAsync(() => zones.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, stop));
    }

    public Task RemoveZoneAsync(string tenantId, int zoneId, CancellationToken stop) =>
        zones.DeleteOneAsync(zone => zone.Id == ZoneState.Key(tenantId, zoneId), stop);

    public async Task<IReadOnlyList<FoundController>> ControllersAsync(string tenantId, CancellationToken stop) =>
        await controllers.Find(found => found.TenantId == tenantId).ToListAsync(stop);

    public async Task SaveControllersAsync(string tenantId, string gatewayId, Inventory inventory, DateTimeOffset seenAt, CancellationToken stop)
    {
        if (inventory.Controllers.Count == 0) return;
        await controllers.BulkWriteAsync(inventory.Controllers.Select(info =>
        {
            var id = $"{gatewayId}/{info.Instance}";
            var found = new FoundController { Id = id, TenantId = tenantId, GatewayId = gatewayId, Info = info, SeenAt = seenAt };
            return new ReplaceOneModel<FoundController>(Builders<FoundController>.Filter.Where(known => known.Id == id), found) { IsUpsert = true };
        }), new BulkWriteOptions { IsOrdered = false }, stop);
    }

    public async Task<IReadOnlyList<GatewayState>> GatewaysAsync(string tenantId, CancellationToken stop) =>
        await gateways.Find(gateway => gateway.TenantId == tenantId).ToListAsync(stop);

    public Task SaveGatewayAsync(GatewayState state, CancellationToken stop) => IgnoringNewerAsync(() => gateways.ReplaceOneAsync(
        gateway => gateway.Id == state.Id && gateway.LastSeen <= state.LastSeen, state, new ReplaceOptions { IsUpsert = true }, stop));

    // When a newer document exists, the filter finds nothing and the upsert tries to insert a second document with the
    // same id. The database refuses that, which is exactly what we want.
    private static async Task IgnoringNewerAsync(Func<Task> write)
    {
        try
        {
            await write();
        }
        catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
        }
        catch (MongoBulkWriteException e) when (e.WriteConcernError is null && e.WriteErrors.All(error => error.Category == ServerErrorCategory.DuplicateKey))
        {
        }
    }
}
