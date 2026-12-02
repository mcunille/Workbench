using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace Workbench.Api;

internal sealed class SupplierStore(string connectionString)
{
    private const string Fields =
        "Id, Name, ContactName, Email, Phone, Address, Notes, Website, SocialLinks, CreatedAtUtc, UpdatedAtUtc, ArchivedAtUtc";
    private const string InsertedFields =
        "inserted.Id, inserted.Name, inserted.ContactName, inserted.Email, inserted.Phone, inserted.Address, " +
        "inserted.Notes, inserted.Website, inserted.SocialLinks, inserted.CreatedAtUtc, inserted.UpdatedAtUtc, inserted.ArchivedAtUtc";

    public async Task<List<Supplier>> ListAsync(Guid tenant, string? search, string status, int offset, int limit, CancellationToken ct)
    {
        await using var connection = new SqlConnection(connectionString);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Fields} FROM dbo.Suppliers
            WHERE TenantId = @TenantId
              AND (@Status = 'all' OR (@Status = 'active' AND ArchivedAtUtc IS NULL)
                                  OR (@Status = 'archived' AND ArchivedAtUtc IS NOT NULL))
              AND (@Search IS NULL OR CHARINDEX(@Search, Name COLLATE Latin1_General_100_CI_AS_SC) > 0)
            ORDER BY Name, Id
            OFFSET @Offset ROWS FETCH NEXT @Limit ROWS ONLY;
            """;
        command.Parameters.Add("@TenantId", SqlDbType.UniqueIdentifier).Value = tenant;
        command.Parameters.Add("@Status", SqlDbType.VarChar, 8).Value = status;
        AddText(command, "@Search", 200, string.IsNullOrEmpty(search) ? null : search);
        command.Parameters.Add("@Offset", SqlDbType.Int).Value = offset;
        command.Parameters.Add("@Limit", SqlDbType.Int).Value = limit;

        await connection.OpenAsync(ct);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var suppliers = new List<Supplier>();
        while (await reader.ReadAsync(ct))
        {
            suppliers.Add(Read(reader));
        }
        return suppliers;
    }

    public Task<Supplier?> FindAsync(Guid tenant, Guid id, CancellationToken ct) =>
        ReadOneAsync(tenant, id, $"SELECT {Fields} FROM dbo.Suppliers WHERE TenantId = @TenantId AND Id = @Id;", ct);

    public async Task<Supplier> CreateAsync(Guid tenant, SupplierInput input, CancellationToken ct)
    {
        var supplier = await ReadOneAsync(tenant, Guid.NewGuid(), $"""
            INSERT dbo.Suppliers (TenantId, Id, Name, ContactName, Email, Phone, Address, Notes, Website, SocialLinks)
            OUTPUT {InsertedFields}
            VALUES (@TenantId, @Id, @Name, NULLIF(@ContactName, ''), NULLIF(@Email, ''), NULLIF(@Phone, ''),
                    NULLIF(@Address, ''), NULLIF(@Notes, ''), NULLIF(@Website, ''), COALESCE(@SocialLinks, N'[]'));
            """, ct, command => BindInput(command, input));
        return supplier ?? throw new InvalidOperationException("The supplier insert returned no row.");
    }

    public Task<Supplier?> UpdateAsync(Guid tenant, Guid id, SupplierInput input, CancellationToken ct)
    {
        if (input is { Name: null, ContactName: null, Email: null, Phone: null, Address: null,
                       Notes: null, Website: null, SocialLinks: null })
        {
            return FindAsync(tenant, id, ct);
        }

        return ReadOneAsync(tenant, id, $"""
            UPDATE dbo.Suppliers
            SET Name = COALESCE(@Name, Name),
                ContactName = CASE WHEN @ContactName IS NULL THEN ContactName ELSE NULLIF(@ContactName, '') END,
                Email = CASE WHEN @Email IS NULL THEN Email ELSE NULLIF(@Email, '') END,
                Phone = CASE WHEN @Phone IS NULL THEN Phone ELSE NULLIF(@Phone, '') END,
                Address = CASE WHEN @Address IS NULL THEN Address ELSE NULLIF(@Address, '') END,
                Notes = CASE WHEN @Notes IS NULL THEN Notes ELSE NULLIF(@Notes, '') END,
                Website = CASE WHEN @Website IS NULL THEN Website ELSE NULLIF(@Website, '') END,
                SocialLinks = COALESCE(@SocialLinks, SocialLinks),
                UpdatedAtUtc = SYSUTCDATETIME()
            OUTPUT {InsertedFields}
            WHERE TenantId = @TenantId AND Id = @Id;
            """, ct, command => BindInput(command, input));
    }

    public Task<Supplier?> SetArchivedAsync(Guid tenant, Guid id, bool archive, CancellationToken ct) =>
        ReadOneAsync(tenant, id, $"""
            DECLARE @Now datetimeoffset(7) = SYSUTCDATETIME();
            UPDATE dbo.Suppliers
            SET ArchivedAtUtc = CASE WHEN @Archive = 1 THEN COALESCE(ArchivedAtUtc, @Now) END,
                UpdatedAtUtc = CASE WHEN (@Archive = 1 AND ArchivedAtUtc IS NULL) OR
                                         (@Archive = 0 AND ArchivedAtUtc IS NOT NULL) THEN @Now ELSE UpdatedAtUtc END
            OUTPUT {InsertedFields}
            WHERE TenantId = @TenantId AND Id = @Id;
            """, ct, command => command.Parameters.Add("@Archive", SqlDbType.Bit).Value = archive);

    public async Task CheckConnectionAsync(CancellationToken ct)
    {
        await using var connection = new SqlConnection(connectionString);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TOP (0) Id FROM dbo.Suppliers;";
        await connection.OpenAsync(ct);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<Supplier?> ReadOneAsync(Guid tenant, Guid id, string sql, CancellationToken ct, Action<SqlCommand>? bind = null)
    {
        await using var connection = new SqlConnection(connectionString);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add("@TenantId", SqlDbType.UniqueIdentifier).Value = tenant;
        command.Parameters.Add("@Id", SqlDbType.UniqueIdentifier).Value = id;
        bind?.Invoke(command);
        await connection.OpenAsync(ct);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var supplier = await reader.ReadAsync(ct) ? Read(reader) : null;
        // SQL Server can emit OUTPUT rows before reporting a failed write.
        await reader.NextResultAsync(ct);
        return supplier;
    }

    private static void BindInput(SqlCommand command, SupplierInput input)
    {
        AddText(command, "@Name", 200, input.Name?.Trim());
        AddText(command, "@ContactName", 200, input.ContactName?.Trim());
        AddText(command, "@Email", 320, input.Email?.Trim());
        AddText(command, "@Phone", 100, input.Phone?.Trim());
        AddText(command, "@Address", 2000, input.Address?.Trim());
        AddText(command, "@Notes", -1, input.Notes?.Trim());
        AddText(command, "@Website", 2048, input.Website?.Trim());
        var links = input.SocialLinks?.Select(link => new SocialLink(link!.Platform.Trim(), link.Url.Trim())).ToArray();
        AddText(command, "@SocialLinks", -1, links is null ? null : JsonSerializer.Serialize(links, JsonSerializerOptions.Web));
    }

    private static void AddText(SqlCommand command, string name, int length, string? value) =>
        command.Parameters.Add(name, SqlDbType.NVarChar, length).Value = (object?)value ?? DBNull.Value;

    private static Supplier Read(SqlDataReader row) => new(
        row.GetGuid(0), row.GetString(1), Text(row, 2), Text(row, 3), Text(row, 4), Text(row, 5), Text(row, 6),
        Text(row, 7), JsonSerializer.Deserialize<SocialLink[]>(row.GetString(8), JsonSerializerOptions.Web)!, row.GetDateTimeOffset(9),
        row.GetDateTimeOffset(10), row.IsDBNull(11) ? null : row.GetDateTimeOffset(11));

    private static string? Text(SqlDataReader row, int ordinal) => row.IsDBNull(ordinal) ? null : row.GetString(ordinal);
}
