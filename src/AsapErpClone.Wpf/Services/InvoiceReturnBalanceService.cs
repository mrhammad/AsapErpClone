using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class InvoiceReturnBalanceService
{
    public const string ReturnedAmountColumn = "returnedAmount";
    public const string HasReturnFlagColumn = "hasSalesReturn";

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public InvoiceReturnBalanceService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public decimal GetTotalReturnedAmount(string invoiceNo)
    {
        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            return 0m;
        }

        return BuildReturnedAmountsByInvoice().GetValueOrDefault(invoiceNo.Trim());
    }

    public IReadOnlyDictionary<string, decimal> BuildReturnedAmountsByInvoice()
    {
        var totals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var returnsSchema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        var returnsTable = _recordStore.Load(returnsSchema);

        foreach (DataRow row in returnsTable.Rows)
        {
            var invoiceNo = ReadText(row, "invoiceNo");
            if (string.IsNullOrWhiteSpace(invoiceNo))
            {
                continue;
            }

            if (ReadText(row, "status").Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var amount = ReadDecimal(row, "returnAmount");
            if (amount <= 0)
            {
                continue;
            }

            totals[invoiceNo] = totals.GetValueOrDefault(invoiceNo) + amount;
        }

        return totals;
    }

    public void ApplyReturnDelta(string invoiceNo, string returnNo, decimal returnDelta)
    {
        if (string.IsNullOrWhiteSpace(invoiceNo) || returnDelta == 0m)
        {
            return;
        }

        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var invoiceRow = salesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReadText(row, "invoiceNo").Equals(invoiceNo.Trim(), StringComparison.OrdinalIgnoreCase));
        if (invoiceRow is null)
        {
            return;
        }

        EnsureReturnedAmountColumn(invoiceRow.Table);
        EnsureHasReturnFlagColumn(invoiceRow.Table);

        var invoiceTotal = ReadDecimal(invoiceRow, "invoiceTotal");
        var paid = ReadDecimal(invoiceRow, "paymentAmount");
        var returned = ReadDecimal(invoiceRow, ReturnedAmountColumn) + returnDelta;
        returned = Math.Min(Math.Max(0m, returned), invoiceTotal > 0 ? invoiceTotal : returned);

        invoiceRow[ReturnedAmountColumn] = returned.ToString("0.00", CultureInfo.InvariantCulture);
        invoiceRow[HasReturnFlagColumn] = returned > 0.01m ? "Yes" : string.Empty;
        ApplyPaymentStatus(invoiceRow, invoiceTotal, paid, returned);
        AppendReturnNote(invoiceRow, returnNo, returnDelta);

        _recordStore.Save(salesSchema, salesTable);
    }

    public void ReconcileRow(
        DataRow invoiceRow,
        string totalColumn = "invoiceTotal",
        IReadOnlyDictionary<string, decimal>? returnedAmountsByInvoice = null)
    {
        EnsureReturnedAmountColumn(invoiceRow.Table);
        EnsureHasReturnFlagColumn(invoiceRow.Table);

        var invoiceNo = ReadText(invoiceRow, "invoiceNo");
        var invoiceTotal = ReadDecimal(invoiceRow, totalColumn);
        var paid = ReadDecimal(invoiceRow, "paymentAmount");
        var storedReturned = ReadDecimal(invoiceRow, ReturnedAmountColumn);
        var computedReturned = string.IsNullOrWhiteSpace(invoiceNo)
            ? 0m
            : returnedAmountsByInvoice?.GetValueOrDefault(invoiceNo.Trim()) ??
              BuildReturnedAmountsByInvoice().GetValueOrDefault(invoiceNo.Trim());
        var returned = Math.Max(storedReturned, computedReturned);
        returned = Math.Min(Math.Max(0m, returned), invoiceTotal > 0 ? invoiceTotal : returned);

        invoiceRow[ReturnedAmountColumn] = returned.ToString("0.00", CultureInfo.InvariantCulture);
        invoiceRow[HasReturnFlagColumn] = returned > 0.01m ? "Yes" : string.Empty;
        ApplyPaymentStatus(invoiceRow, invoiceTotal, paid, returned);
    }

    /// <summary>
    /// A sale return is settled the moment it is posted: stock is returned to inventory
    /// and the customer receivable is reduced by the credit note. A cash refund is a
    /// separate, explicit action. Therefore the return status reflects settlement:
    ///  - a cash refund that has actually been processed -> Processed (REFUNDED)
    ///  - otherwise the return is settled by the credit note -> Adjusted (COMPLETED)
    /// The return is never left in a misleading "Pending" state once it is saved,
    /// because the ledgers (stock + receivable) are already updated at save time.
    /// </summary>
    public static string ResolveRefundStatus(
        decimal refundAmount,
        decimal returnAmount,
        decimal invoicePaidAmount)
    {
        _ = invoicePaidAmount;

        if (returnAmount <= 0)
        {
            return SalesReturnRefundStatus.Pending;
        }

        return refundAmount > 0.01m
            ? SalesReturnRefundStatus.Processed
            : SalesReturnRefundStatus.Adjusted;
    }

    public static decimal GetCashRefundDue(decimal returnAmount, decimal invoicePaidAmount) =>
        Math.Min(Math.Max(0m, returnAmount), Math.Max(0m, invoicePaidAmount));

    public static decimal ResolveOutstanding(decimal invoiceTotal, decimal paidAmount, decimal returnedAmount) =>
        Math.Max(0m, invoiceTotal - paidAmount - returnedAmount);

    public static string ResolvePaymentStatus(decimal invoiceTotal, decimal paidAmount, decimal returnedAmount)
    {
        if (invoiceTotal <= 0m)
        {
            return "Unpaid";
        }

        var outstanding = ResolveOutstanding(invoiceTotal, paidAmount, returnedAmount);
        if (outstanding <= 0.01m)
        {
            return returnedAmount > 0.01m && paidAmount <= 0.01m
                ? "Returned"
                : "Paid";
        }

        return paidAmount > 0.01m ? "Partial" : "Unpaid";
    }

    public static bool IsInvoicePaymentClosed(DataRow row, string totalColumn = "invoiceTotal")
    {
        if (row.Table.Columns.Contains("paymentStatus"))
        {
            var status = row["paymentStatus"]?.ToString()?.Trim() ?? string.Empty;
            if (status.Equals("Paid", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("Returned", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var total = ReadDecimal(row, totalColumn);
        var paid = ReadDecimal(row, "paymentAmount");
        var returned = ReadDecimal(row, ReturnedAmountColumn);
        return total > 0m && ResolveOutstanding(total, paid, returned) <= 0.01m;
    }

    private static void ApplyPaymentStatus(DataRow invoiceRow, decimal invoiceTotal, decimal paid, decimal returned)
    {
        if (!invoiceRow.Table.Columns.Contains("paymentStatus"))
        {
            return;
        }

        invoiceRow["paymentStatus"] = ResolvePaymentStatus(invoiceTotal, paid, returned);
    }

    private static void AppendReturnNote(DataRow invoiceRow, string returnNo, decimal returnDelta)
    {
        if (!invoiceRow.Table.Columns.Contains("notes"))
        {
            return;
        }

        var existingNotes = ReadText(invoiceRow, "notes");
        var note = returnDelta >= 0
            ? $"Sale return {returnNo} adjusted receivable by {returnDelta:0.00} on {DateTime.Today:yyyy-MM-dd}."
            : $"Sale return {returnNo} receivable adjustment reversed by {Math.Abs(returnDelta):0.00} on {DateTime.Today:yyyy-MM-dd}.";
        invoiceRow["notes"] = string.IsNullOrWhiteSpace(existingNotes)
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
