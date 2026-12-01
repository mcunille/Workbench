// Copyright (c) 2026 The White Stag Collection.
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Workbench.Server.IntegrationTests.Infrastructure;

// Shared, immutable histories are created through production commands. Every case
// restores its own database and creates fresh authentication before exercising it.
public abstract class SupplierScenarioFixture(SqlServerFixture sqlServer, params string[] names) : IAsyncLifetime
{
    internal sealed record Scenario(SqlServerFixture.SqlDatabaseTemplate Database, SupplierContextState Context, string DataJson);
    private readonly Dictionary<string, Scenario> _snapshots = new();

    public async Task InitializeAsync()
    {
        foreach (var name in names) _snapshots.Add(name, await sqlServer.GetSupplierScenarioAsync(name));
    }
    public Task DisposeAsync() => Task.CompletedTask; // The collection owns the disposable SQL container.

    internal async Task<PreparedSupplierScenario> OpenAsync(string name)
    {
        var snapshot = _snapshots[name];
        var data = JsonNode.Parse(snapshot.DataJson)!.AsObject();
        var database = await sqlServer.RestoreTemplateAsync(snapshot.Database);
        // RestoreAsync takes ownership, including cleanup if reconstruction fails.
        var context = await SupplierPaymentTestContext.RestoreAsync(database, snapshot.Context);
        return new(context, data);
    }

    internal static async Task<Scenario> CreateAsync(SqlServerFixture server, string? name, Scenario? preparedBase = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var creditContext = name == "exportVolume" ? await SupplierCreditTestContext.OpenAsync(server) : null;
        await using var context = creditContext?.Payments ?? (preparedBase is null
            ? await SupplierCorrectionFixture.OpenAsync(server)
            : await SupplierPaymentTestContext.RestoreAsync(await server.RestoreTemplateAsync(preparedBase.Database), preparedBase.Context));
        var data = creditContext is not null ? await SeedExportVolumeAsync(creditContext)
            : name is null ? new JsonObject() : await SeedAsync(context, name);
        var recognition = context.Bills.Recognition;
        var state = new SupplierContextState(context.Allocation.Journal.ConfigurationVersion,
            recognition.PurchaseOrderId, recognition.SupplierId, recognition.PurchaseOrderVersion,
            JsonSerializer.Serialize(recognition.Accounts), context.Bank, context.Advance);
        // Do not retain a usable contained credential or live session in the backup.
        var principal = new SqlConnectionStringBuilder(context.Allocation.Journal.Application.WebConnectionString).UserID;
        await context.Allocation.Journal.Connection.CloseAsync();
        await context.Bills.AdminAsync($"DELETE FROM [Identity].Sessions; DROP USER [{principal.Replace("]", "]]")}];");
        var database = await server.CaptureTemplateAsync(context.Allocation.Journal.Application.AdminConnectionString);
        var label = name is null ? "supplier base" : $"supplier history '{name}'";
        Console.WriteLine($"Prepared {label} in {clock.Elapsed.TotalSeconds:F3}s; startup remains included in process and gate wall time.");
        return new(database, state, data.ToJsonString());
    }

    private static async Task<JsonObject> SeedExportVolumeAsync(SupplierCreditTestContext context)
    {
        await context.EnableCashCorrectionsAsync();
        var clearing = await context.PrepareRefundClearingAsync();
        var repayment = await context.RepaymentAsync([(clearing.Clearing, "3")]);
        var originalId = Guid.Parse(repayment["sourceId"]!.GetValue<string>());
        var replacement = await context.RepaymentCommandAsync([(clearing.Clearing, "2")], "2026-09-22");
        var correction = await context.CorrectionCommandAsync("RefundRepayment", originalId, replacement, "2026-09-22");
        await context.CaptureCashCorrectionPlanAsync("RefundRepayment", correction);
        await context.CorrectAsync("RefundRepayment", correction);
        for (var index = 0; index < 50; index++)
            await context.Payments.RecordAsync(await context.Payments.CommandAsync("1", "2026-09-19"));
        return new JsonObject
        {
            ["originalRepayment"] = originalId.ToString(),
            ["replacementRepayment"] = replacement["cashSourceId"]!.DeepClone()
        };
    }

    private static async Task<JsonObject> SeedAsync(SupplierPaymentTestContext context, string name)
    {
        var data = new JsonObject();
        if (name == "bill100")
        {
            data["bill"] = (await context.Allocation.BillAsync("100")).ToString();
            return data;
        }
        if (name == "exportCutoffs")
        {
            var payment = await context.CommandAsync("100", "2026-09-10");
            await context.RecordAsync(payment);
            var funding = Guid.Parse(payment["paymentId"]!.ToString());
            var bill = await context.Allocation.BillAsync("150");
            var before = await context.Bills.ScalarAsync<DateTimeOffset>("SELECT SYSDATETIMEOFFSET() AT TIME ZONE 'UTC'");
            data["before"] = before.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            await context.Allocation.ApplyAsync(await context.Allocation.CommandAsync(funding, bill));
        }
        else if (name is "payment100" or "application100" or "embedded100" or "embedded150" or "embedded300" or "racePayment" or "raceEmbedded")
        {
            // These tests own correction, inverse or competing-command behavior. Their
            // prerequisite bills/payments remain real production commands, shared once.
            var billAmount = name.StartsWith("race", StringComparison.Ordinal) ? "200" : name == "embedded300" ? "300" : name == "embedded150" ? "150" : "100";
            var paymentAmount = name == "embedded300" ? "300" : "100";
            var bill = await context.Allocation.BillAsync(billAmount);
            var payment = await context.CommandAsync(paymentAmount);
            if (name.StartsWith("embedded", StringComparison.Ordinal) || name == "raceEmbedded")
                await context.AllocateAsync(payment, bill, paymentAmount);
            var posted = await context.RecordAsync(payment);
            var funding = Guid.Parse(payment["paymentId"]!.ToString());
            if (name == "application100") posted = await context.Allocation.ApplyAsync(await context.Allocation.CommandAsync(funding, bill));
            data["bill"] = bill.ToString(); data["funding"] = funding.ToString();
            data["posted"] = posted;
            if (name == "raceEmbedded")
            {
                data["correction"] = await SupplierCorrectionFixture.CorrectionAsync(context, funding);
                data["reverse"] = await SupplierCorrectionFixture.ReverseAsync(context, Guid.Parse(posted["applicationIds"]![0]!.ToString()));
            }
            if (name == "embedded150")
                foreach (var amount in new[] { "80", "120" })
                {
                    var replacement = await context.CommandAsync(amount, "2026-09-20"); await context.AllocateAsync(replacement, bill, amount);
                    data["replacement" + amount] = replacement.DeepClone();
                    data["correction" + amount] = await SupplierCorrectionFixture.CorrectionAsync(context, funding, replacement);
                }
        }
        else if (name == "refundedCredit")
        {
            var credit = await context.Allocation.SourceAsync("CreditReceivable", "18");
            var refund = await context.Allocation.SourceAsync("RefundClearing", "18", "2026-09-15", context.Bank);
            await context.Allocation.ParticipantAsync(credit, refund, amount: 18);
            data["credit"] = credit.ToString(); data["refund"] = refund.ToString();
        }
        else if (name is "mixed" or "compensation")
        {
            var bill = await context.Allocation.BillAsync("150");
            var payment = await context.CommandAsync("120"); await context.AllocateAsync(payment, bill, "60");
            var posted = await context.RecordAsync(payment); var id = Guid.Parse(payment["paymentId"]!.ToString());
            var applied = await context.Allocation.ApplyAsync(await context.Allocation.CommandAsync(id, bill, name == "mixed" ? "30" : "60"));
            var embedded = Guid.Parse(posted["applicationIds"]![0]!.ToString());
            var standalone = Guid.Parse(applied["applicationIds"]![0]!.ToString());
            await context.Bills.ExecuteAsync("ReverseSupplierApplication", Guid.NewGuid(), await SupplierCorrectionFixture.ReverseAsync(context, embedded));
            if (name == "compensation")
                await context.Bills.ExecuteAsync("ReverseSupplierApplication", Guid.NewGuid(), await SupplierCorrectionFixture.ReverseAsync(context, standalone));
            Assert.True((await SupplierReconciliationTests.Read(context)).IsComplete);
            var before = await context.Bills.ScalarAsync<DateTimeOffset>("SELECT SYSDATETIMEOFFSET()");
            JsonObject? replacement = null;
            if (name == "mixed")
            {
                replacement = await context.CommandAsync("80", "2026-09-20"); await context.AllocateAsync(replacement, bill, "50");
            }
            await context.Bills.ExecuteAsync("CorrectSupplierPayment", Guid.NewGuid(), await SupplierCorrectionFixture.CorrectionAsync(context, id, replacement));
            if (name == "mixed") data["before"] = before.ToUniversalTime().ToString("O");
            else { data["embedded"] = embedded.ToString(); data["standalone"] = standalone.ToString(); }
        }
        else if (name == "equalLines")
        {
            var first = await context.Allocation.BillAsync("60");
            await context.Bills.AdminAsync("UPDATE Accounting.Accounts SET Version=NEWID(),Name='Later payable snapshot' WHERE Purpose='SupplierPayable'");
            var second = await context.Allocation.BillAsync("60");
            var payment = await context.CommandAsync("120"); await context.AllocateAsync(payment, first, "60"); await context.AllocateAsync(payment, second, "60");
            await context.RecordAsync(payment);
            await context.Bills.ExecuteAsync("CorrectSupplierPayment", Guid.NewGuid(), await SupplierCorrectionFixture.CorrectionAsync(context, Guid.Parse(payment["paymentId"]!.ToString())));
            data["first"] = first.ToString(); data["second"] = second.ToString();
        }
        else if (name.StartsWith("sources", StringComparison.Ordinal))
        {
            var bill = await context.Allocation.BillAsync("100");
            var payment = await context.CommandAsync(); await context.RecordAsync(payment);
            var funding = Guid.Parse(payment["paymentId"]!.ToString());
            var applied = await context.Allocation.ApplyAsync(await context.Allocation.CommandAsync(funding, bill, "60"));
            data["application"] = applied["applicationIds"]![0]!.DeepClone();
            var reverse = await SupplierCorrectionFixture.ReverseAsync(context, Guid.Parse(applied["applicationIds"]![0]!.ToString()));
            if (name == "sourcesTrue")
            {
                var retain = await context.Allocation.CommandAsync(funding, bill, "40", "2026-09-20");
                reverse["reapplications"] = new JsonArray(new JsonObject
                {
                    ["fundingItemId"] = funding.ToString(),
                    ["expectedFundingItemVersion"] = retain["expectedFundingItemVersion"]!.DeepClone(),
                    ["billId"] = bill.ToString(),
                    ["itemId"] = bill.ToString(),
                    ["expectedItemVersion"] = retain["targets"]![0]!["expectedItemVersion"]!.DeepClone(),
                    ["amount"] = "40"
                });
            }
            await context.Bills.ExecuteAsync("ReverseSupplierApplication", Guid.NewGuid(), reverse);
        }
        else if (name == "coordination")
        {
            var bill = await context.Allocation.BillAsync("100"); var payment = await context.CommandAsync(); await context.RecordAsync(payment);
            var funding = Guid.Parse(payment["paymentId"]!.ToString());
            var applied = await context.Allocation.ApplyAsync(await context.Allocation.CommandAsync(funding, bill));
            var (document, _) = await context.Bills.SeedDocumentAsync();
            var revision = await context.Bills.ScalarAsync<Guid>($"SELECT RevisionId FROM Purchasing.PurchaseOrderDocuments WHERE Id='{document}'");
            var replacement = await context.CommandAsync("100", "2026-09-20"); await context.AllocateAsync(replacement, bill, "100");
            replacement["evidence"] = new JsonObject { ["documents"] = new JsonArray(new JsonObject { ["documentId"] = document.ToString(), ["revisionId"] = revision.ToString() }), ["missingEvidenceReason"] = null };
            data["bill"] = bill.ToString(); data["funding"] = funding.ToString(); data["application"] = applied["applicationIds"]![0]!.DeepClone();
            data["document"] = document.ToString(); data["replacement"] = replacement.DeepClone();
            data["correction"] = await SupplierCorrectionFixture.CorrectionAsync(context, funding, replacement);
        }
        else if (name == "closure")
        {
            var bill = await context.Allocation.BillAsync("1");
            var payment = await context.CommandAsync("1"); await context.RecordAsync(payment);
            var funding = Guid.Parse(payment["paymentId"]!.ToString());
            var applied = await context.Allocation.ApplyAsync(await context.Allocation.CommandAsync(funding, bill, "1", "2026-09-20"));
            var application = Guid.Parse(applied["applicationIds"]![0]!.ToString());
            await context.Bills.ExecuteAsync("ReverseSupplierApplication", Guid.NewGuid(), await SupplierCorrectionFixture.ReverseAsync(context, application));
            data["application"] = application.ToString(); data["command"] = await SupplierCorrectionFixture.CorrectionAsync(context, funding);
        }
        else if (name == "restoredDebt")
        {
            var first = await context.Allocation.BillAsync("100"); var second = await context.Allocation.BillAsync("100");
            var payment = await context.CommandAsync(); await context.AllocateAsync(payment, first, "100");
            var posted = await context.RecordAsync(payment); var id = Guid.Parse(payment["paymentId"]!.ToString());
            await context.Bills.ExecuteAsync("ReverseSupplierApplication", Guid.NewGuid(), await SupplierCorrectionFixture.ReverseAsync(context, Guid.Parse(posted["applicationIds"]![0]!.ToString())));
            var laterPayment = await context.CommandAsync("100", "2026-09-20"); await context.AllocateAsync(laterPayment, first, "100"); await context.RecordAsync(laterPayment);
            await context.Allocation.ApplyAsync(await context.Allocation.CommandAsync(id, second, "40", "2026-09-20"));
            data["first"] = first.ToString(); data["second"] = second.ToString(); data["id"] = id.ToString(); data["laterPayment"] = laterPayment;
            data["command"] = await SupplierCorrectionFixture.CorrectionAsync(context, id);
        }
        else if (name == "recovery")
        {
            var bill = await context.Allocation.BillAsync("150"); var (document, revision) = await context.Bills.SeedDocumentAsync();
            var payment = await context.CommandAsync("100", "2026-09-10");
            payment["evidence"] = new JsonObject { ["documents"] = new JsonArray(new JsonObject { ["documentId"] = document.ToString(), ["revisionId"] = revision.ToString() }), ["missingEvidenceReason"] = null };
            var request = Guid.NewGuid(); var receipt = await context.RecordAsync(payment, request);
            var applied = await context.Allocation.ApplyAsync(await context.Allocation.CommandAsync(Guid.Parse(payment["paymentId"]!.ToString()), bill, "60"));
            var reverse = await SupplierCorrectionFixture.ReverseAsync(context, Guid.Parse(applied["applicationIds"]![0]!.ToString()));
            var reversalRequest = Guid.NewGuid(); var reversed = await context.Bills.ExecuteAsync("ReverseSupplierApplication", reversalRequest, reverse);
            data["document"] = document.ToString(); data["revision"] = revision.ToString(); data["payment"] = payment;
            data["request"] = request.ToString(); data["receipt"] = receipt; data["reverse"] = reverse;
            data["reversalRequest"] = reversalRequest.ToString(); data["reversed"] = reversed;
            // One recovery history carries bill, non-bill correction, payment and inverse receipts.
            data["billReceipt"] = JsonNode.Parse(await context.Bills.ScalarAsync<string>($"SELECT RequestId requestId,JSON_QUERY(CanonicalInput) command,JSON_QUERY(ResultJson) receipt FROM Purchasing.SupplierBillReceipts WHERE BillId='{bill}' AND Operation='Post' FOR JSON PATH,WITHOUT_ARRAY_WRAPPER"));
            var invoice = await context.Bills.Recognition.CommandAsync("Invoice", cost: "40"); var invoiceRequest = Guid.NewGuid();
            var invoiceReceipt = await context.Bills.Recognition.PostAsync(invoice.ToJsonString(), invoiceRequest);
            data["beforeInvoiceCorrection"] = (await context.Bills.ScalarAsync<DateTimeOffset>("SELECT SYSDATETIMEOFFSET()")).ToUniversalTime().ToString("O");
            await context.Bills.Recognition.CorrectAsync((await PurchaseRecognitionCorrectionTests.CorrectionAsync(context.Bills.Recognition, invoice, "30")).ToJsonString());
            data["invoice"] = invoice; data["invoiceRequest"] = invoiceRequest.ToString(); data["invoiceReceipt"] = JsonSerializer.Serialize(invoiceReceipt);
            await SupplierOpenItemRecoveryTests.PostOtherTenantHistoryAsync(context.Bills);
        }
        else if (name.StartsWith("receipt", StringComparison.Ordinal))
        {
            var bill = await context.Allocation.BillAsync("100"); var payment = await context.CommandAsync(); await context.AllocateAsync(payment, bill, "100");
            var posted = await context.RecordAsync(payment); var id = Guid.Parse(payment["paymentId"]!.ToString());
            JsonObject input;
            if (name == "receiptTrue")
            {
                input = await SupplierCorrectionFixture.ReverseAsync(context, Guid.Parse(posted["applicationIds"]![0]!.ToString()));
                input["reapplications"] = new JsonArray(new JsonObject
                {
                    ["fundingItemId"] = id.ToString(),
                    ["expectedFundingItemVersion"] = await context.Allocation.VersionAsync(id),
                    ["billId"] = bill.ToString(),
                    ["itemId"] = bill.ToString(),
                    ["expectedItemVersion"] = await context.Allocation.VersionAsync(bill),
                    ["amount"] = "40"
                });
            }
            else
            {
                var replacement = await context.CommandAsync("40", "2026-09-20"); await context.AllocateAsync(replacement, bill, "40");
                input = await SupplierCorrectionFixture.CorrectionAsync(context, id, replacement);
            }
            data["input"] = input;
        }
        else throw new ArgumentOutOfRangeException(nameof(name));
        return data;
    }
}

public sealed class SupplierCorrectionScenarios(SqlServerFixture server) : SupplierScenarioFixture(server,
    "coordination", "closure", "restoredDebt", "receiptFalse", "receiptTrue", "application100", "racePayment", "raceEmbedded", "embedded150");

public sealed class SupplierAllocationCorrectionScenarios(SqlServerFixture server) : SupplierScenarioFixture(server,
    "payment100", "application100", "embedded100");

public sealed class SupplierParticipantScenarios(SqlServerFixture server) : SupplierScenarioFixture(server, "embedded300", "refundedCredit");

public sealed class SupplierReconciliationScenarios(SqlServerFixture server) : SupplierScenarioFixture(server,
    "mixed", "compensation", "equalLines", "sourcesFalse", "sourcesTrue");

public sealed class ReconciliationExportScenarios(SqlServerFixture server) : SupplierScenarioFixture(server, "exportCutoffs", "mixed");
public sealed class ReconciliationExportRaceScenarios(SqlServerFixture server) : SupplierScenarioFixture(server, "exportCutoffs");
public sealed class ReconciliationExportVolumeScenarios(SqlServerFixture server) : SupplierScenarioFixture(server, "exportVolume");

public sealed class SupplierRecoveryScenarios(SqlServerFixture server) : SupplierScenarioFixture(server, "recovery");

public sealed class SupplierIsolationScenarios(SqlServerFixture server) : SupplierScenarioFixture(server, "sourcesFalse", "bill100");


internal sealed record SupplierContextState(Guid ConfigurationVersion, Guid PurchaseOrderId, Guid SupplierId,
    string PurchaseOrderVersion, string AccountsJson, Guid Bank, Guid Advance);

internal sealed record PreparedSupplierScenario(SupplierPaymentTestContext Context, JsonObject Data) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Context.DisposeAsync();
}
