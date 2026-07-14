using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Keeps purchase returnedAmount / paymentStatus / outstanding in sync with purchase returns.
/// </summary>
public sealed class PurchaseReturnBalanceService
{
    public const string ReturnedAmountColumn = InvoiceReturnBalanceService.ReturnedAmountColumn;
    public const string HasReturnFlagColumn = "hasPurchaseReturn";

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public PurchaseReturnBalanceService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyDictionary<string, decimal> BuildReturnedAmountsByPurchase()
    {
        var totals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var returnsSchema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var returnsTable = _recordStore.Load(returnsSchema);

        foreach (DataRow row in returnsTable.Rows)
        {
            if (ReadText(row, "status").Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var purchaseNo = ReadText(row, "referenceBill");
            if (string.IsNullOrWhiteSpace(purchaseNo))
            {
                continue;
            }

            var amount = ReadDecimal(row, "returnAmount");
            if (amount <= 0)
            {
                continue;
            }

            totals[purchaseNo] = totals.GetValueOrDefault(purchaseNo) + amount;
        }

        return totals;
    }

    public void ApplyReturnDelta(string purchaseNo, string returnNo, decimal returnDelta)
    {
        if (string.IsNullOrWhiteSpace(purchaseNo) || returnDelta == 0m)
        {
            return;
        }

        var purchasesSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var purchasesTable = _recordStore.Load(purchasesSchema);
        var purchaseRow = purchasesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row =>
                ReadText(row, "purchaseNo").Equals(purchaseNo.Trim(), StringComparison.OrdinalIgnoreCase));
        if (purchaseRow is null)
        {
            return;
        }

        EnsureReturnedAmountColumn(purchaseRow.Table);
        EnsureHasReturnFlagColumn(purchaseRow.Table);

        var purchaseTotal = ReadDecimal(purchaseRow, "grandTotal");
        var paid = ReadDecimal(purchaseRow, "paymentAmount");
        var returned = ReadDecimal(purchaseRow, ReturnedAmountColumn) + returnDelta;
        returned = Math.Min(Math.Max(0m, returned), purchaseTotal > 0 ? purchaseTotal : returned);

        purchaseRow[ReturnedAmountColumn] = returned.ToString("0.00", CultureInfo.InvariantCulture);
        purchaseRow[HasReturnFlagColumn] = returned > 0.01m ? "Yes" : string.Empty;
        ApplyPaymentStatus(purchaseRow, purchaseTotal, paid, returned);
        AppendReturnNote(purchaseRow, returnNo, returnDelta);

        _recordStore.Save(purchasesSchema, purchasesTable);
    }

    public void ReconcileRow(
        DataRow purchaseRow,
        IReadOnlyDictionary<string, decimal>? returnedAmountsByPurchase = null)
    {
        EnsureReturnedAmountColumn(purchaseRow.Table);
        EnsureHasReturnFlagColumn(purchaseRow.Table);

        var purchaseNo = ReadText(purchaseRow, "purchaseNo");
        var purchaseTotal = ReadDecimal(purchaseRow, "grandTotal");
        var paid = ReadDecimal(purchaseRow, "paymentAmount");
        var storedReturned = ReadDecimal(purchaseRow, ReturnedAmountColumn);
        var computedReturned = string.IsNullOrWhiteSpace(purchaseNo)
            ? 0m
            : returnedAmountsByPurchase?.GetValueOrDefault(purchaseNo.Trim()) ??
              BuildReturnedAmountsByPurchase().GetValueOrDefault(purchaseNo.Trim());
        var returned = Math.Max(storedReturned, computedReturned);
        returned = Math.Min(Math.Max(0m, returned), purchaseTotal > 0 ? purchaseTotal : returned);

        purchaseRow[ReturnedAmountColumn] = returned.ToString("0.00", CultureInfo.InvariantCulture);
        purchaseRow[HasReturnFlagColumn] = returned > 0.01m ? "Yes" : string.Empty;
        ApplyPaymentStatus(purchaseRow, purchaseTotal, paid, returned);
    }

    /// <summary>
    /// Standard AP flow: return amount first clears unpaid purchase payable, and only
    /// the excess (if any) is a cash refund due from supplier.
    /// </summary>
    public static string ResolveSettlementStatus(
        decimal settledAmount,
        decimal returnAmount,
        decimal purchaseTotalAmount,
        decimal purchasePaidAmount)
    {
        if (returnAmount <= 0)
        {
            return "Pending Settlement";
        }

        var cashRefundDue = GetCashRefundDue(returnAmount, purchaseTotalAmount, purchasePaidAmount);
        if (cashRefundDue <= 0.01m)
        {
            return "Completed";
        }

        if (settledAmount + 0.01m >= cashRefundDue)
        {
            return "Completed";
        }

        return settledAmount > 0.01m ? "Partially Settled" : "Pending Settlement";
    }

    public static decimal GetCashRefundDue(decimal returnAmount, decimal purchaseTotalAmount, decimal purchasePaidAmount)
    {
        var normalizedReturn = Math.Max(0m, returnAmount);
        var normalizedTotal = Math.Max(0m, purchaseTotalAmount);
        var normalizedPaid = Math.Max(0m, purchasePaidAmount);
        var unpaidOutstanding = Math.Max(normalizedTotal - normalizedPaid, 0m);
        var refundableExcess = Math.Max(normalizedReturn - unpaidOutstanding, 0m);
        return Math.Min(refundableExcess, normalizedPaid);
    }

    private static void ApplyPaymentStatus(DataRow purchaseRow, decimal purchaseTotal, decimal paid, decimal returned)
    {
        if (!purchaseRow.Table.Columns.Contains("paymentStatus"))
        {
            return;
        }

        purchaseRow["paymentStatus"] = InvoiceReturnBalanceService.ResolvePaymentStatus(
            purchaseTotal,
            paid,
            returned);
    }

    private static void AppendReturnNote(DataRow purchaseRow, string returnNo, decimal returnDelta)
    {
        if (!purchaseRow.Table.Columns.Contains("notes"))
        {
            return;
        }

        var existingNotes = ReadText(purchaseRow, "notes");
        var note = returnDelta >= 0
            ? $"Purchase return {returnNo} adjusted payable by {returnDelta:0.00} on {DateTime.Today:yyyy-MM-dd}."
            : $"Purchase return {returnNo} payable adjustment reversed by {Math.Abs(returnDelta):0.00} on {DateTime.Today:yyyy-MM-dd}.";
        purchaseRow["notes"] = string.IsNullOrWhiteSpace(existingNotes)
            ? note
            : $"{existingNotes}{Environment.NewLine}{note}";
    }

    private static void EnsureReturnedAmountColumn(DataTable table)
    {
        if (!table.Columns.Contains(ReturnedAmountColumn))
        {
            table.Columns.Add(ReturnedAmountColumn, typeof(string));
        }
    }

    public static void EnsureHasReturnFlagColumn(DataTable table)
    {
        if (!table.Columns.Contains(HasReturnFlagColumn))
        {
            table.Columns.Add(HasReturnFlagColumn, typeof(string));
        }
    }

    private static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback = 0m)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        return decimal.TryParse(row[column]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }
}
