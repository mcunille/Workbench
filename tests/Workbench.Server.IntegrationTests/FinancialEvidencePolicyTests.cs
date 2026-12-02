// Copyright (c) 2026 The White Stag Collection.
using Microsoft.Data.SqlClient;
using System.Data;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class FinancialEvidencePolicyTests(SqlServerFixture sqlServer)
{
    [Theory]
    [InlineData("2026-09-01", "2026-09-28T18:00:00Z", 7, "2033-09-28T18:00:00Z")]
    public async Task DeadlineUsesLaterAnchorAndCalendarYears(string postingDate, string recordedAt, int? years, string? expected)
    {
        // GIVEN independently chosen exact boundary instants, including indefinite and unrepresentable policies.
        await using var database = await sqlServer.CreateMigratedDatabaseAsync();
        await using var connection = new SqlConnection(database.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT Accounting.FinancialRetentionDeadline(@posting,@recorded,@years)", connection);
        var posting = command.Parameters.Add("@posting", SqlDbType.Date);
        var recorded = command.Parameters.Add("@recorded", SqlDbType.DateTimeOffset);
        var retention = command.Parameters.Add("@years", SqlDbType.Int);
        (string PostingDate, string RecordedAt, int? Years, string? Deadline)[] cases =
        [
            (postingDate, recordedAt, years, expected),
            ("2027-01-01", "2026-09-28T18:00:00Z", 7, "2034-01-01T00:00:00Z"),
            ("2024-02-01", "2024-02-29T12:00:00Z", 1, "2025-02-28T12:00:00Z"),
            ("2026-09-01", "2026-09-28T18:00:00Z", null, null),
            ("9999-01-01", "2026-09-28T18:00:00Z", 7, null)
        ];
        // WHEN the production SQL helper calculates the deadline THEN calendar clamping and UTC anchoring are exact.
        foreach (var (casePostingDate, caseRecordedAt, caseYears, deadline) in cases)
        {
            posting.Value = DateTime.Parse(casePostingDate);
            recorded.Value = DateTimeOffset.Parse(caseRecordedAt);
            retention.Value = (object?)caseYears ?? DBNull.Value;
            var result = await command.ExecuteScalarAsync();
            Assert.Equal(deadline is null ? DBNull.Value : (object)DateTimeOffset.Parse(deadline), result);
        }
    }
}
