using System.Data;
using System.Globalization;
using System.Linq;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ChartOfAccountBalanceService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly PaymentAccountLedgerService _paymentAccountLedgerService;

    public ChartOfAccountBalanceService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        PaymentAccountLedgerService paymentAccountLedgerService)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _paymentAccountLedgerService = paymentAccountLedgerService;
    }

    public bool SyncStoredBalances(ModuleSchema chartSchema, DataTable chartTable, DataTable paymentTable, ModuleSchema paymentSchema)
    {
        if (!chartTable.Columns.Contains("accountName"))
        {
            return false;
        }

        if (!chartTable.Columns.Contains("balance"))
        {
            chartTable.Columns.Add("balance", typeof(string));
        }

        var linkedPaymentBalanceByChartAccount = BuildLinkedPaymentBalanceByChartAccount(paymentTable, paymentSchema);
        var journalNetByAccount = BuildJournalNetByAccount();
        var balanceByAccount = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        foreach (DataRow row in chartTable.Rows)
        {
            var accountName = ReadText(row, "accountName");
            if (string.IsNullOrWhiteSpace(accountName))
            {
                continue;
            }

            if (IsHeaderAccount(row))
            {
                continue;
            }

            var openingBalance = ReadDecimal(row, "openingBalance");
            balanceByAccount[accountName] = linkedPaymentBalanceByChartAccount.TryGetValue(accountName, out var linkedBalance)
                ? linkedBalance
                : openingBalance + journalNetByAccount.GetValueOrDefault(accountName);
        }

        foreach (DataRow row in chartTable.Rows.Cast<DataRow>().OrderByDescending(IsHeaderAccount).ThenByDescending(ReadLevel))
        {
            if (!IsHeaderAccount(row))
            {
                continue;
            }

            var accountName = ReadText(row, "accountName");
            balanceByAccount[accountName] = chartTable.Rows.Cast<DataRow>()
                .Where(child => ReadText(child, "parentAccount").Equals(accountName, StringComparison.OrdinalIgnoreCase))
                .Sum(child => balanceByAccount.GetValueOrDefault(ReadText(child, "accountName")));
        }

        var changed = false;
        foreach (DataRow row in chartTable.Rows)
        {
            var accountName = ReadText(row, "accountName");
            var computed = string.IsNullOrWhiteSpace(accountName)
                ? 0m
                : balanceByAccount.GetValueOrDefault(accountName);
            var formatted = computed.ToString("0.00", CultureInfo.InvariantCulture);
            if (!AmountsEqual(ReadText(row, "balance"), computed))
            {
                row["balance"] = formatted;
                changed = true;
            }
        }

        return changed;
    }

    private Dictionary<string, decimal> BuildLinkedPaymentBalanceByChartAccount(DataTable paymentTable, ModuleSchema paymentSchema)
    {
        var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow paymentRow in paymentTable.Rows)
        {
            var linkedAccountName = PaymentAccountLookupService.ExtractChartAccountName(ReadText(paymentRow, "linkedAccount"));
            if (string.IsNullOrWhiteSpace(linkedAccountName))
            {
                continue;
            }

            var paymentValues = paymentSchema.Fields.ToDictionary(
                field => field.Key,
                field => ReadText(paymentRow, field.Key),
                StringComparer.OrdinalIgnoreCase);
            var currentBalance = _paymentAccountLedgerService.Build(paymentValues).CurrentBalance;
            map[linkedAccountName] = map.GetValueOrDefault(linkedAccountName) + currentBalance;
        }

        return map;
    }

    private Dictionary<string, decimal> BuildJournalNetByAccount()
    {
        var netByAccount = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var schema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var table = _recordStore.Load(schema);
        foreach (DataRow row in table.Rows)
        {
            var amount = ReadDecimal(row, "amount");
            if (amount == 0)
            {
                continue;
            }

            var debitAccount = ReadText(row, "debitAccount");
            var creditAccount = ReadText(row, "creditAccount");
            if (!string.IsNullOrWhiteSpace(debitAccount))
            {
                netByAccount[debitAccount] = netByAccount.GetValueOrDefault(debitAccount) + amount;
            }

            if (!string.IsNullOrWhiteSpace(creditAccount))
            {
                netByAccount[creditAccount] = netByAccount.GetValueOrDefault(creditAccount) - amount;
            }
        }

        return netByAccount;
    }

    private static bool IsHeaderAccount(DataRow row) =>
        ReadText(row, "accountClass").Contains("Header", StringComparison.OrdinalIgnoreCase);

    private static int ReadLevel(DataRow row) =>
        int.TryParse(ReadText(row, "level"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var level)
            ? level
            : 0;

    private static bool AmountsEqual(string? storedValue, decimal computed)
    {
        if (!decimal.TryParse(storedValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
        {
            return computed == 0m;
        }

        return parsed == computed;
    }

    private static string ReadText(DataRow row, string column) =>
        row.Table.Columns.Contains(column) ? row[column]?.ToString()?.Trim() ?? string.Empty : string.Empty;

    private static decimal ReadDecimal(DataRow row, string column)
    {
        return decimal.TryParse(ReadText(row, column), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }
}
