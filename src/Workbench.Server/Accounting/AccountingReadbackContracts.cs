// Copyright (c) 2026 The White Stag Collection.
namespace Workbench.Server.Accounting;

public sealed record AccountingReadback(DateOnly PostingThrough, DateTimeOffset RecordedThrough, string? Currency,
    int Scale, ReportTotals LedgerTotals, IReadOnlyList<AccountingReadbackAccount> TrialBalance,
    IReadOnlyList<AccountingReadbackLine> AccountJournal, IReadOnlyList<AccountingReadbackCorrection> Corrections,
    AccountingReadbackReconciliation SupplierReconciliation);

public sealed record AccountingReadbackAccount(Guid AccountId, string Code, string Name,
    string DebitActivity, string CreditActivity, string DebitMinusCredit);

public sealed record AccountingReadbackLine(Guid AccountId, Guid AccountVersion, string AccountCode, string AccountName,
    string AccountPurpose, Guid JournalId, int Ordinal, long Sequence, Guid SourceEventId, string SourceKind, Guid SourceId,
    Guid SourceRevisionId, string EventKind, DateOnly PostingDate, DateTimeOffset RecordedAtUtc, string Debit, string Credit);

public sealed record AccountingReadbackCorrection(Guid Id, Guid OriginalJournalId, Guid ReversalJournalId,
    Guid? ReplacementJournalId, DateOnly PostingDate, DateTimeOffset RecordedAtUtc);

public sealed record AccountingReadbackReconciliation(IReadOnlyList<SupplierControlBalance> Controls,
    IReadOnlyList<AccountingReadbackItem> Items, IReadOnlyList<AccountingReadbackMovement> Movements,
    IReadOnlyList<AccountingReadbackAttribution> Attributions, SupplierReportTotals Totals,
    bool IsComplete, int UnresolvedTenantControlCount);

public sealed record AccountingReadbackItem(Guid Id, string ControlFamily, string Currency, Guid SupplierId,
    Guid PurchaseOrderId, Guid? BillId, string SourceKind, Guid SourceId, Guid SourceRevisionId, Guid? AccountId, string Balance);

public sealed record AccountingReadbackMovement(Guid Id, Guid ItemId, Guid GroupId, string EventKind, Guid SourceEventId,
    Guid? RecognitionEventId, DateOnly PostingDate, DateTimeOffset RecordedAtUtc, string Amount);

public sealed record AccountingReadbackAttribution(Guid Id, Guid MovementId, Guid JournalId, int JournalOrdinal,
    Guid AccountId, Guid AccountVersion, string Amount);
