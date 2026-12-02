// Copyright (c) 2026 The White Stag Collection.
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Workbench.Server.IntegrationTests.Infrastructure;

internal sealed record SupplierCashClearingHistory(Guid Bill, Guid OriginalCredit, Guid SuccessorCredit, Guid Refund, Guid Clearing);

public class SupplierCashClearingFixture(SqlServerFixture sqlServer) : IAsyncLifetime
{
    private SqlServerFixture.SqlDatabaseTemplate? _database;
    private SupplierContextState? _state;
    private SupplierCashClearingHistory? _history;

    public virtual async Task InitializeAsync()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await using (var context = await SupplierCreditTestContext.OpenAsync(sqlServer))
        {
            await context.EnableCashCorrectionsAsync();
            _history = await PrepareAsync(context);
            var recognition = context.Bills.Recognition;
            _state = new SupplierContextState(context.Bills.Journal.ConfigurationVersion,
                recognition.PurchaseOrderId, recognition.SupplierId, recognition.PurchaseOrderVersion,
                JsonSerializer.Serialize(recognition.Accounts), context.Bank, context.Payments.Advance);
            _database = await CaptureAsync(context);
        }
        Console.WriteLine($"Prepared genuine refund-clearing history in {clock.Elapsed.TotalSeconds:F3}s; included in process and gate wall time.");
    }

    private protected async Task<SqlServerFixture.SqlDatabaseTemplate> CaptureAsync(SupplierCreditTestContext context)
    {
        var principal = new SqlConnectionStringBuilder(context.Bills.Journal.Application.WebConnectionString).UserID;
        await context.Bills.Journal.Connection.CloseAsync();
        await context.Bills.AdminAsync($"DELETE FROM [Identity].Sessions; DROP USER [{principal.Replace("]", "]]")}];");
        return await sqlServer.CaptureTemplateAsync(context.Bills.Journal.Application.AdminConnectionString);
    }

    internal Task<(SupplierCreditTestContext Context, SupplierCashClearingHistory History)> OpenAsync() => OpenAsync(_database);

    private protected async Task<(SupplierCreditTestContext Context, SupplierCashClearingHistory History)> OpenAsync(SqlServerFixture.SqlDatabaseTemplate? snapshot)
    {
        var database = await sqlServer.RestoreTemplateAsync(snapshot ?? throw new InvalidOperationException("History is not prepared."));
        var payments = await SupplierPaymentTestContext.RestoreAsync(database, _state ?? throw new InvalidOperationException("History is not prepared."));
        return (await SupplierCreditTestContext.RestoreAsync(payments), _history ?? throw new InvalidOperationException("History is not prepared."));
    }

    internal virtual async Task<SupplierCashClearingHistory> PrepareAsync(SupplierCreditTestContext context)
    {
        var history = await context.PrepareRefundClearingAsync();
        return new(history.Bill, history.OriginalCredit, history.SuccessorCredit, history.Refund, history.Clearing);
    }

    public virtual Task DisposeAsync() => Task.CompletedTask; // The collection owns the disposable SQL container and backups.
}

public sealed class SupplierCashAuthorityFixture(SqlServerFixture server) : SupplierCashClearingFixture(server)
{
    private SqlServerFixture.SqlDatabaseTemplate? _pending;
    private SqlServerFixture.SqlDatabaseTemplate? _posted;
    private string _previewInput = null!;
    private string _replayInput = null!;
    internal Guid Request { get; } = Guid.NewGuid();
    internal string Receipt { get; private set; } = null!;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var original = await OpenAsync();
        await using (var context = original.Context)
        {
            var history = original.History;
            var repayment = await context.RepaymentAsync([(history.Clearing, "8")]);
            var replacement = await context.RefundCommandAsync([(history.SuccessorCredit, "10")], "2026-09-22");
            var command = await context.CorrectionCommandAsync("Refund", history.Refund, replacement, "2026-09-22");
            command["sourceDecisions"]!.AsArray().Add(new JsonObject
            {
                ["sourceKind"] = "SupplierRefundRepayment",
                ["sourceId"] = repayment["sourceId"]!.DeepClone(),
                ["expectedSourceVersion"] = repayment["version"]!.DeepClone(),
                ["replacement"] = null,
            });
            await context.Bills.AdminAsync("DELETE [Identity].RoleClaims WHERE ClaimType='workbench/permission' AND ClaimValue='SupplierRefundRepaymentsRecord'");
            _previewInput = command.ToJsonString();
            _pending = await CaptureAsync(context);
        }

        // The authorization test exercises actual previews and replays. This command supplies their authentic receipt.
        var opened = await OpenAsync(_pending);
        await using var posting = opened.Context;
        var input = JsonNode.Parse(_previewInput)!.AsObject();
        await posting.CaptureCashCorrectionPlanAsync("Refund", input);
        Receipt = (await posting.CorrectAsync("Refund", input, Request)).ToJsonString();
        _replayInput = input.ToJsonString();
        _posted = await CaptureAsync(posting);
    }

    internal Task<(SupplierCreditTestContext Context, SupplierCashClearingHistory History)> OpenPendingAsync() => OpenAsync(_pending);
    internal Task<(SupplierCreditTestContext Context, SupplierCashClearingHistory History)> OpenPostedAsync() => OpenAsync(_posted);
    internal JsonObject PreviewInput() => JsonNode.Parse(_previewInput)!.AsObject();
    internal JsonObject ReplayInput() => JsonNode.Parse(_replayInput)!.AsObject();
}
