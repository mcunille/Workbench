// Copyright (c) 2026 The White Stag Collection.
namespace Workbench.Server.Accounting;

public sealed record ReconciliationExportReport(int SchemaVersion, DateOnly PostingThrough,
    DateTimeOffset RecordedThrough, string? Currency, int Scale, ReportTotals Totals,
    IReadOnlyList<ReconciliationExportAccount> TrialBalance, IReadOnlyList<ReconciliationExportJournal> Journals,
    IReadOnlyList<ReconciliationExportCorrection> Corrections, IReadOnlyList<SupplierControlBalance> SupplierControls,
    bool SupplierReconciliationComplete, int UnresolvedTenantControlCount, ReconciliationExportSupplierEvidence SupplierEvidence);

public sealed record ReconciliationExportAccount(Guid AccountId, string DebitActivity, string CreditActivity, string DebitMinusCredit);
public sealed record ReconciliationExportJournal(Guid Id, long Sequence, Guid SourceEventId, string SourceKind,
    Guid SourceId, Guid SourceRevision, string EventKind, string Currency, int Scale, DateOnly PostingDate,
    DateTimeOffset RecordedAtUtc, IReadOnlyList<ReconciliationExportLine> Lines);
public sealed record ReconciliationExportLine(int Ordinal, Guid AccountId, Guid AccountVersion, string AccountCode,
    string AccountName, string AccountPurpose, string Debit, string Credit);
public sealed record ReconciliationExportCorrection(Guid Id, Guid OriginalJournalId, Guid ReversalJournalId, Guid? ReplacementJournalId);

public sealed record ReconciliationExportSupplierEvidence(IReadOnlyList<ReconciliationExportSupplierItem> Items,
    IReadOnlyList<ReconciliationExportMovement> Movements, IReadOnlyList<ReconciliationExportAttribution> Attributions,
    IReadOnlyList<ReconciliationExportLineReference> UnresolvedJournalLines);
public sealed record ReconciliationExportSupplierItem(Guid Id, string Kind, string Currency, Guid SupplierId,
    Guid PurchaseOrderId, Guid? BillId, string SourceKind, Guid SourceId, Guid SourceRevisionId, IReadOnlyList<Guid> ControlAccountIds);
public sealed record ReconciliationExportMovement(Guid Id, Guid ItemId, Guid GroupId, long GroupSequence,
    string EventKind, Guid SourceEventId, DateOnly PostingDate, DateTimeOffset RecordedAtUtc, string Amount, bool HasValidEvidence);
public sealed record ReconciliationExportAttribution(Guid Id, Guid GroupId, Guid MovementId, Guid JournalId,
    int Ordinal, Guid AccountId, Guid AccountVersion, string Amount);
public sealed record ReconciliationExportLineReference(Guid JournalId, int Ordinal);
