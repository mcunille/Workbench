// Copyright (c) 2026 The White Stag Collection.
using System.Numerics;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Workbench.Server.Persistence;
using static Workbench.Server.Accounting.SupplierReconciliationQueries;

namespace Workbench.Server.Accounting;

internal static class AccountingReadbackExport
{
    private const int CaptureLimit = 10_000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static Task<IResult> Download(HttpContext http, string? postingThrough, string? recordedThrough,
        WorkbenchDbContext db, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (http.Request.Query.Keys.Any(key => key is not ("postingThrough" or "recordedThrough")))
            return Task.FromResult(JournalReportEndpoints.InvalidFilter());
        var filter = SupplierReportFilters.Parse(http, db.TenantContext.RequireTenantId(), "readback", protection);
        if (filter is null) return Task.FromResult(JournalReportEndpoints.InvalidFilter());
        return ReadSnapshot(db, filter, snapshot => Task.FromResult(Attachment(snapshot)), ct, CaptureLimit);
    }

    private static IResult Attachment(Snapshot snapshot)
    {
        string Amount(BigInteger units) => Money(units, snapshot.Scale);
        var lines = snapshot.Observe(snapshot.Lines).Where(line => snapshot.Visible(snapshot.Journals[line.JournalId]))
            .OrderBy(line => snapshot.Journals[line.JournalId].PostingDate)
            .ThenBy(line => snapshot.Journals[line.JournalId].Sequence).ThenBy(line => line.Ordinal).ToArray();
        var journal = snapshot.Observe(lines).Select(line =>
        {
            var entry = snapshot.Journals[line.JournalId];
            var source = snapshot.Sources[entry.SourceEventId];
            return new AccountingReadbackLine(line.AccountId, line.AccountVersion, line.AccountCode, line.AccountName,
                line.AccountPurpose, line.JournalId, line.Ordinal, entry.Sequence, source.Id, source.SourceKind,
                source.SourceId, source.SourceRevision, source.EventKind, entry.PostingDate, entry.RecordedAtUtc,
                Amount(Units(line.Debit)), Amount(Units(line.Credit)));
        }).ToArray();
        var ledgerTotal = (Debit: BigInteger.Zero, Credit: BigInteger.Zero);
        var balance = new List<AccountingReadbackAccount>();
        foreach (var account in snapshot.Observe(lines.GroupBy(line => line.AccountId)).OrderBy(account => account.Key))
        {
            var total = (Debit: BigInteger.Zero, Credit: BigInteger.Zero);
            foreach (var line in snapshot.Observe(account))
            {
                total.Debit += Units(line.Debit);
                total.Credit += Units(line.Credit);
            }
            ledgerTotal.Debit += total.Debit;
            ledgerTotal.Credit += total.Credit;
            var latestLine = account.Last();
            balance.Add(new(account.Key, latestLine.AccountCode, latestLine.AccountName,
                Amount(total.Debit), Amount(total.Credit), Amount(total.Debit - total.Credit)));
        }

        var corrections = snapshot.Observe(snapshot.Corrections).Where(correction =>
            snapshot.Visible(snapshot.Journals[correction.ReversalJournalId]))
            .OrderBy(correction => correction.PostingDate).ThenBy(correction => correction.Id)
            .Select(correction => new AccountingReadbackCorrection(correction.Id, correction.OriginalJournalId,
                correction.ReversalJournalId, correction.ReplacementJournalId, correction.PostingDate, correction.RecordedAtUtc)).ToArray();
        var controls = snapshot.Reconcile().OrderBy(row => row.ControlFamily, StringComparer.Ordinal)
            .ThenBy(row => row.Currency, StringComparer.Ordinal).ThenBy(row => row.AccountId).ToArray();
        var items = snapshot.SelectedItems.OrderBy(item => item.Id).Select(item => new AccountingReadbackItem(item.Id,
            Family(item.Kind), item.Currency, item.SupplierId, item.PurchaseOrderId, item.BillId, item.SourceKind,
            item.SourceId, item.SourceRevisionId, snapshot.ItemControl(item.Id)?.AccountId, Amount(snapshot.Balance(item.Id)))).ToArray();
        var movements = snapshot.Observe(snapshot.Movements).Where(snapshot.Visible).OrderBy(move => move.PostingDate)
            .ThenBy(move => move.RecordedAtUtc).ThenBy(move => move.Id).Select(move => new AccountingReadbackMovement(move.Id,
                move.ItemId, move.GroupId, move.EventKind, move.SourceEventId, move.RecognitionEventId, move.PostingDate,
                move.RecordedAtUtc, Amount(Units(move.Amount)))).ToArray();
        var movementIds = movements.Select(move => move.Id).ToHashSet();
        var journalLines = lines.Select(line => (line.JournalId, line.Ordinal)).ToHashSet();
        var attributions = snapshot.Observe(snapshot.Attributions).Where(attribution =>
                movementIds.Contains(attribution.MovementId) || journalLines.Contains((attribution.JournalId, attribution.Ordinal)))
            .OrderBy(attribution => attribution.JournalId).ThenBy(attribution => attribution.Ordinal).ThenBy(attribution => attribution.Id)
            .Select(attribution => new AccountingReadbackAttribution(attribution.Id, attribution.MovementId, attribution.JournalId,
                attribution.Ordinal, attribution.AccountId, attribution.AccountVersion, Amount(Units(attribution.Amount)))).ToArray();
        var reconciliation = new AccountingReadbackReconciliation(controls, items, movements, attributions,
            snapshot.Totals(items.Select(item => (item.ControlFamily, Units(item.Balance)))),
            controls.All(control => control.IsComplete) && snapshot.UnknownCount == 0, snapshot.UnknownCount);

        var export = new AccountingReadback(snapshot.Filter.PostingThrough, snapshot.Filter.RecordedThrough!.Value,
            snapshot.Currency, snapshot.Scale, new(Amount(ledgerTotal.Debit), Amount(ledgerTotal.Credit)),
            balance, journal, corrections, reconciliation);
        return Results.File(JsonSerializer.SerializeToUtf8Bytes(export, JsonOptions), "application/json", "accounting-readback.json");
    }
}
