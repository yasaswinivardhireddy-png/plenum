using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;

namespace Plenum.WorkOrders;

/// <summary>The work orders of one tenant. Every call is a stored procedure that gets the tenant as a parameter.</summary>
public sealed class WorkOrderStore
{
    private readonly string tenant;

    public WorkOrderStore(string tenant) => this.tenant = tenant;

    /// <summary>Returns the number of the existing order when the external id is already known.</summary>
    public int Create(string externalId, string site, string location, string title, string description, int priority) =>
        (int)Query("dbo.WorkOrder_Create", ("@ExternalId", externalId), ("@Site", site), ("@Location", location),
            ("@Title", title), ("@Description", description), ("@Priority", priority))[0]["Number"];

    /// <summary>Returns null when this tenant has no order with that number.</summary>
    public WorkOrder Get(int number) => Query("dbo.WorkOrder_Get", ("@Number", number)).Select(Map).SingleOrDefault();

    public List<WorkOrder> FindByLocation(string site, string location, int max) =>
        Query("dbo.WorkOrder_FindByLocation", ("@Site", site), ("@Location", location), ("@Max", max)).ConvertAll(Map);

    /// <summary>Reads one page of the list. The total counts every order that matches the filters.</summary>
    public List<WorkOrder> List(string status, string search, string sort, bool descending, int page, int pageSize, out int total)
    {
        var rows = Query("dbo.WorkOrder_List", ("@Status", status), ("@Search", search), ("@Sort", sort),
            ("@Descending", descending), ("@Page", page), ("@PageSize", pageSize));
        total = rows.Count == 0 ? 0 : (int)rows[0]["Total"];
        return rows.ConvertAll(Map);
    }

    /// <summary>Returns false when somebody changed the order after this version was read.</summary>
    public bool Assign(int number, byte[] version, string assignedTo) =>
        (int)Query("dbo.WorkOrder_Assign", ("@Number", number), ("@Version", version), ("@AssignedTo", assignedTo))[0]["Changed"] == 1;

    /// <inheritdoc cref="Assign"/>
    public bool Close(int number, byte[] version, string resolution) =>
        (int)Query("dbo.WorkOrder_Close", ("@Number", number), ("@Version", version), ("@Resolution", resolution))[0]["Changed"] == 1;

    private List<DataRow> Query(string procedure, params (string Name, object Value)[] parameters)
    {
        using var adapter = new SqlDataAdapter(procedure, Settings.ConnectionString);
        adapter.SelectCommand.CommandType = CommandType.StoredProcedure;
        adapter.SelectCommand.Parameters.AddWithValue("@TenantId", tenant);
        foreach (var (name, value) in parameters) adapter.SelectCommand.Parameters.AddWithValue(name, value);
        var table = new DataTable();
        adapter.Fill(table);
        return table.AsEnumerable().ToList();
    }

    private static WorkOrder Map(DataRow row) => new()
    {
        Number = (int)row["Number"],
        ExternalId = (string)row["ExternalId"],
        Site = (string)row["Site"],
        Location = (string)row["Location"],
        Title = (string)row["Title"],
        Description = (string)row["Description"],
        Priority = (int)row["Priority"],
        Status = (string)row["Status"],
        AssignedTo = (string)row["AssignedTo"],
        CreatedAt = Utc(row["CreatedAt"]).Value,
        UpdatedAt = Utc(row["UpdatedAt"]).Value,
        ClosedAt = Utc(row["ClosedAt"]),
        Resolution = (string)row["Resolution"],
        Version = (byte[])row["Version"]
    };

    // datetime2 has no time zone. Without the kind, the SOAP answer would not say that the time is UTC.
    private static DateTime? Utc(object value) =>
        value is DateTime time ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : null;
}
