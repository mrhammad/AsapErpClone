namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Connects Chart of Accounts, Journal Vouchers, and operational modules (sales, purchases, POS, returns).
/// </summary>
public sealed class GeneralLedgerLinkService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ChartOfAccountPostingSetupService _postingSetup;
    private readonly JournalVoucherSyncService _journalSync;
    private readonly ChartOfAccountValidationService _chartAccountValidation;

    public GeneralLedgerLinkService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _postingSetup = new ChartOfAccountPostingSetupService(recordStore, schemaCatalog);
        _journalSync = new JournalVoucherSyncService(recordStore, schemaCatalog);
        _chartAccountValidation = new ChartOfAccountValidationService(recordStore, schemaCatalog);
    }

    public GeneralLedgerLinkResult LinkSystem(ErpWorkflowService? workflowService = null, bool tryPostDraftSales = false)
    {
        var messages = new List<string>();
        var warnings = new List<string>();

        IReadOnlyList<string> accountChanges;
        try
        {
            accountChanges = _postingSetup.EnsureRequiredAccounts();
            if (accountChanges.Count > 0)
            {
                messages.Add($"Chart: {string.Join("; ", accountChanges)}");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Chart setup: {ex.Message}");
            accountChanges = [];
        }

        var syncedDocuments = 0;
        try
        {
            syncedDocuments = _journalSync.SyncMissingVouchers();
            if (syncedDocuments > 0)
            {
                messages.Add($"Synced {syncedDocuments} sales/purchase voucher(s).");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Document vouchers: {ex.Message}");
        }

        var syncedPayments = 0;
        try
        {
            syncedPayments = _journalSync.SyncPaymentVouchers(_chartAccountValidation);
            if (syncedPayments > 0)
            {
                messages.Add($"Synced {syncedPayments} payment voucher(s).");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Payment vouchers: {ex.Message}");
        }

        var syncedReturns = 0;
        try
        {
            syncedReturns = _journalSync.SyncReturnVouchers(_chartAccountValidation);
            if (syncedReturns > 0)
            {
                messages.Add($"Synced {syncedReturns} return voucher(s).");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Return vouchers: {ex.Message}");
        }

        var postedSales = 0;
        if (tryPostDraftSales && workflowService is not null)
        {
            try
            {
                postedSales = _journalSync.TryPostDraftSalesInvoices(workflowService);
                if (postedSales > 0)
                {
                    messages.Add($"Posted {postedSales} draft sale(s) to GL.");
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Draft sales posting: {ex.Message}");
            }
        }

        var summaryParts = new List<string>();
        if (messages.Count > 0)
        {
            summaryParts.Add(string.Join(" ", messages));
        }

        if (warnings.Count > 0)
        {
            summaryParts.Add(string.Join(" ", warnings));
        }

        if (summaryParts.Count == 0)
        {
            summaryParts.Add("Chart of accounts and journal vouchers are already linked.");
        }

        return new GeneralLedgerLinkResult(
            AccountsEnsured: accountChanges.Count,
            DocumentVouchersSynced: syncedDocuments,
            PaymentVouchersSynced: syncedPayments,
            ReturnVouchersSynced: syncedReturns,
            DraftSalesPosted: postedSales,
            Summary: string.Join(" ", summaryParts));
    }
}

public sealed record GeneralLedgerLinkResult(
    int AccountsEnsured,
    int DocumentVouchersSynced,
    int PaymentVouchersSynced,
    int ReturnVouchersSynced,
    int DraftSalesPosted,
    string Summary);
