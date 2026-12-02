// Copyright (c) 2026 The White Stag Collection.
using System.Numerics;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Workbench.Server.Persistence;
using static Workbench.Server.Accounting.SupplierReconciliationQueries;

namespace Workbench.Server.Accounting;

internal static class ReconciliationExport
{
    internal static Task<IResult> Read(HttpContext http, string? postingThrough, string? recordedThrough,
        WorkbenchDbContext db, IDataProtectionProvider protection, IOptions<JsonOptions> json, CancellationToken ct)
    {
        if (http.Request.Query.Keys.Any(key => key is not ("postingThrough" or "recordedThrough")))
            return Task.FromResult(JournalReportEndpoints.InvalidFilter());

        return Run(http, db, protection, "reconciliation-export", snapshot =>
        {
            try
            {
                var report = BuildReport(snapshot);
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(Results.Stream(
                    stream => JsonSerializer.SerializeAsync(stream, report, json.Value.SerializerOptions, ct),
                    "application/json; charset=utf-8", "accounting-reconciliation.json"));
            }
            catch (InvalidOperationException error) when (error.InnerException is OperationCanceledException && ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }
        }, ct);
    }

    private static ReconciliationExportReport BuildReport(Snapshot snapshot)
    {
        var scale = snapshot.Currency is null ? 4 : snapshot.Scale;
        var lines = snapshot.Observe(snapshot.Lines).Where(line => snapshot.Visible(snapshot.Journals[line.JournalId]))
            .ToLookup(line => line.JournalId);
        var balances = new Dictionary<Guid, (BigInteger Debit, BigInteger Credit)>();
        var journals = snapshot.Observe(snapshot.Observe(snapshot.Journals.Values).Where(snapshot.Visible)
            .OrderBy(j => j.PostingDate, snapshot.CancellationComparer<DateOnly>()).ThenBy(j => j.Sequence))
            .Select(journal =>
            {
                var source = snapshot.Sources[journal.SourceEventId];
                var journalLines = snapshot.Observe(snapshot.Observe(lines[journal.Id])
                    .OrderBy(line => line.Ordinal, snapshot.CancellationComparer<int>())).Select(line =>
                {
                    var debit = Units(line.Debit);
                    var credit = Units(line.Credit);
                    var balance = balances.GetValueOrDefault(line.AccountId);
                    balances[line.AccountId] = (balance.Debit + debit, balance.Credit + credit);
                    return new ReconciliationExportLine(line.Ordinal, line.AccountId, line.AccountVersion, line.AccountCode,
                        line.AccountName, line.AccountPurpose, EvidenceMoney(debit, journal.Scale), EvidenceMoney(credit, journal.Scale));
                }).ToArray();
                return new ReconciliationExportJournal(journal.Id, journal.Sequence, source.Id, source.SourceKind,
                    source.SourceId, source.SourceRevision, source.EventKind, journal.Currency, journal.Scale,
                    journal.PostingDate, journal.RecordedAtUtc, journalLines);
            }).ToArray();
        var trialBalance = snapshot.Observe(snapshot.Observe(balances)
            .OrderBy(pair => pair.Key, snapshot.CancellationComparer<Guid>())).Select(pair =>
            new ReconciliationExportAccount(pair.Key, EvidenceMoney(pair.Value.Debit, scale), EvidenceMoney(pair.Value.Credit, scale),
                EvidenceMoney(pair.Value.Debit - pair.Value.Credit, scale))).ToArray();
        var totals = snapshot.Observe(balances.Values).Aggregate((Debit: BigInteger.Zero, Credit: BigInteger.Zero),
            (total, account) => (total.Debit + account.Debit, total.Credit + account.Credit));

        var visibleJournalIds = snapshot.Observe(journals).Select(j => j.Id).ToHashSet();
        var journalsBySource = snapshot.Observe(snapshot.Journals.Values).ToLookup(journal =>
        {
            var source = snapshot.Sources[journal.SourceEventId];
            return (source.SourceKind, source.SourceId);
        });
        var corrections = snapshot.Observe(snapshot.Observe(snapshot.Corrections).Where(group => visibleJournalIds.Contains(group.ReversalJournalId))
            .OrderBy(group => group.Id, snapshot.CancellationComparer<Guid>())).Select(group =>
            {
                var replacement = group.ReplacementJournalId ?? snapshot.SupplierReplacementJournal(group, journalsBySource);
                return new ReconciliationExportCorrection(group.Id, group.OriginalJournalId, group.ReversalJournalId,
                    replacement is { } id && visibleJournalIds.Contains(id) ? id : null);
            }).ToArray();

        var unresolvedLines = new List<(Guid JournalId, int Ordinal)>();
        var controls = snapshot.Reconcile(unresolvedLines, EvidenceMoney).OrderBy(row => row.AccountId).ThenBy(row => row.Currency, StringComparer.Ordinal)
            .ThenBy(row => row.ControlFamily, StringComparer.Ordinal).ToArray();
        var complete = snapshot.UnknownCount == 0 && controls.All(row => row.IsComplete);
        return new(1, snapshot.Filter.PostingThrough, snapshot.Filter.RecordedThrough!.Value, snapshot.Currency, scale,
            new(EvidenceMoney(totals.Debit, scale), EvidenceMoney(totals.Credit, scale)), trialBalance, journals, corrections,
            controls, complete, snapshot.UnknownCount, BuildSupplierEvidence(snapshot, visibleJournalIds, unresolvedLines));
    }

    private static ReconciliationExportSupplierEvidence BuildSupplierEvidence(Snapshot snapshot, HashSet<Guid> journalIds,
        List<(Guid JournalId, int Ordinal)> unresolvedLines)
    {
        var visibleMovements = snapshot.Observe(snapshot.Movements).Where(snapshot.Visible).ToArray();
        var itemIds = snapshot.Observe(visibleMovements).Select(move => move.ItemId).ToHashSet();
        var visibleItems = snapshot.Observe(snapshot.Items).Where(item => itemIds.Contains(item.Id)).ToDictionary(item => item.Id);
        var controlsByItem = snapshot.Observe(snapshot.Controls).ToLookup(control => control.ItemId);
        var items = snapshot.Observe(snapshot.Observe(visibleItems.Values)
            .OrderBy(item => item.Id, snapshot.CancellationComparer<Guid>())).Select(item =>
            new ReconciliationExportSupplierItem(item.Id, item.Kind, item.Currency, item.SupplierId, item.PurchaseOrderId,
                item.BillId, item.SourceKind, item.SourceId, item.SourceRevisionId,
                controlsByItem[item.Id].Select(control => control.AccountId).Distinct().Order().ToArray())).ToArray();
        var movements = snapshot.Observe(snapshot.Observe(visibleMovements).OrderBy(move => move.PostingDate, snapshot.CancellationComparer<DateOnly>())
            .ThenBy(move => snapshot.Groups[move.GroupId].Sequence).ThenBy(move => move.Id))
            .Select(move =>
            {
                var group = snapshot.Groups[move.GroupId];
                return new ReconciliationExportMovement(move.Id, move.ItemId, move.GroupId, group.Sequence, move.EventKind,
                    move.SourceEventId, move.PostingDate, group.RecordedAtUtc, EvidenceMoney(Units(move.Amount), snapshot.Scale),
                    visibleItems.TryGetValue(move.ItemId, out var item) && snapshot.ValidMovement(move, item));
            }).ToArray();
        var movementIds = snapshot.Observe(movements).Select(move => move.Id).ToHashSet();
        var attributions = snapshot.Observe(snapshot.Observe(snapshot.Attributions)
            .Where(row => movementIds.Contains(row.MovementId) || journalIds.Contains(row.JournalId))
            .OrderBy(row => row.Id, snapshot.CancellationComparer<Guid>())).Select(row =>
                new ReconciliationExportAttribution(row.Id, row.GroupId, row.MovementId, row.JournalId, row.Ordinal,
                    row.AccountId, row.AccountVersion, EvidenceMoney(Units(row.Amount), snapshot.Scale))).ToArray();
        var unresolved = snapshot.Observe(snapshot.Observe(unresolvedLines)
            .OrderBy(line => line.JournalId, snapshot.CancellationComparer<Guid>()).ThenBy(line => line.Ordinal))
            .Select(line => new ReconciliationExportLineReference(line.JournalId, line.Ordinal)).ToArray();
        return new(items, movements, attributions, unresolved);
    }
}
