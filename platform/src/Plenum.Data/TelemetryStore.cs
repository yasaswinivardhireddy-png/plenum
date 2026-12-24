using System.Globalization;
using Azure.Data.Tables;
using Plenum.Contracts;

namespace Plenum.Data;

/// <summary>
/// The history of all readings in Azure Table Storage.
///
/// One partition holds one site for one hour. A gateway's polling round is then a single write request, and a day of one
/// zone is 24 small reads that run at the same time. The row key names the zone and the moment, so writing the same
/// reading twice changes nothing.
/// </summary>
public sealed class TelemetryStore(TableServiceClient service)
{
    private const int LargestTransaction = 100;
    private readonly TableClient table = service.GetTableClient("telemetry");

    public Task CreateAsync(CancellationToken stop) => table.CreateIfNotExistsAsync(stop);

    public Task WriteAsync(string tenantId, int siteId, IEnumerable<(int ZoneId, Reading Reading)> readings, CancellationToken stop)
    {
        var transactions = readings
            .Select(row => ToEntity(tenantId, siteId, row.ZoneId, row.Reading))
            .DistinctBy(entity => (entity.PartitionKey, entity.RowKey))
            .GroupBy(entity => entity.PartitionKey)
            .SelectMany(partition => partition.Chunk(LargestTransaction));
        return Parallel.ForEachAsync(transactions, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = stop },
            async (rows, token) => await table.SubmitTransactionAsync(
                rows.Select(row => new TableTransactionAction(TableTransactionActionType.UpsertReplace, row)), token));
    }

    /// <summary>Returns the readings of a zone, oldest first.</summary>
    public async Task<IReadOnlyList<Reading>> ReadAsync(
        string tenantId, int siteId, int zoneId, DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var hours = new List<DateTimeOffset>();
        for (var hour = new DateTimeOffset(from.UtcDateTime.Date.AddHours(from.UtcDateTime.Hour), TimeSpan.Zero); hour <= to; hour = hour.AddHours(1))
            hours.Add(hour);
        var parts = await Task.WhenAll(hours.Select(async hour =>
        {
            var filter = TableClient.CreateQueryFilter(
                $"PartitionKey eq {Partition(tenantId, siteId, hour)} and RowKey ge {Row(zoneId, from)} and RowKey le {Row(zoneId, to)}");
            var rows = new List<Reading>();
            await foreach (var entity in table.QueryAsync<TableEntity>(filter, cancellationToken: stop)) rows.Add(ToReading(entity));
            return rows;
        }));
        return [.. parts.SelectMany(rows => rows)];
    }

    private static string Partition(string tenantId, int siteId, DateTimeOffset at) =>
        string.Create(CultureInfo.InvariantCulture, $"{tenantId}|{siteId}|{at.UtcDateTime:yyyyMMddHH}");

    private static string Row(int zoneId, DateTimeOffset at) =>
        string.Create(CultureInfo.InvariantCulture, $"{zoneId:D9}|{at.ToUnixTimeMilliseconds():D14}");

    private static TableEntity ToEntity(string tenantId, int siteId, int zoneId, Reading reading) =>
        new(Partition(tenantId, siteId, reading.At), Row(zoneId, reading.At))
        {
            ["Controller"] = (long)reading.Controller,
            ["ZoneTemp"] = reading.ZoneTemp,
            ["DischargeTemp"] = reading.DischargeTemp,
            ["SupplyTemp"] = reading.SupplyTemp,
            ["Airflow"] = reading.Airflow,
            ["Damper"] = reading.Damper,
            ["Reheat"] = reading.Reheat,
            ["CoolSetpoint"] = reading.CoolSetpoint,
            ["HeatSetpoint"] = reading.HeatSetpoint,
            ["Occupied"] = reading.Occupied,
        };

    private static Reading ToReading(TableEntity row) => new(
        (uint)row.GetInt64("Controller")!.Value,
        DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(row.RowKey.AsSpan(row.RowKey.IndexOf('|', StringComparison.Ordinal) + 1), CultureInfo.InvariantCulture)),
        Number(row, "ZoneTemp"), Number(row, "DischargeTemp"), Number(row, "SupplyTemp"), Number(row, "Airflow"), Number(row, "Damper"),
        Number(row, "Reheat"), Number(row, "CoolSetpoint"), Number(row, "HeatSetpoint"), row.GetBoolean("Occupied")!.Value);

    private static double Number(TableEntity row, string name) => row.GetDouble(name)!.Value;
}
