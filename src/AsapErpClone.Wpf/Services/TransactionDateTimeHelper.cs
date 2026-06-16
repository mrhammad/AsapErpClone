using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public static class TransactionDateTimeHelper
{
    public const string StorageFormat = "yyyy-MM-dd HH:mm:ss";
    public const string DisplayFormat = "dd MMM, yyyy HH:mm:ss";
    public const string DisplayDateFormat = "dd/MM/yyyy";
    public const string DisplayTimeFormat = "hh:mm tt";
    public const string DisplayShortDateFormat = "dd MMM, yyyy";

    private static readonly string[] ParseFormats =
    [
        StorageFormat,
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd",
        "dd/MM/yyyy HH:mm:ss",
        "dd/MM/yyyy HH:mm",
        "dd/MM/yyyy",
        "dd-MMM-yyyy HH:mm:ss",
        "dd-MMM-yyyy"
    ];

    public static string ToStorage(DateTime value) =>
        value.ToString(StorageFormat, CultureInfo.InvariantCulture);

    public static string ToStorageNow() => ToStorage(DateTime.Now);

    public static string ToStorageFromDatePicker(DateTime? selectedDate, DateTime? existingValue = null)
    {
        return ToStorage(FromDatePicker(selectedDate, existingValue));
    }

    public static DateTime FromDatePicker(DateTime? selectedDate, DateTime? existingValue = null)
    {
        if (existingValue.HasValue && HasMeaningfulTime(existingValue.Value))
        {
            var date = (selectedDate ?? existingValue.Value).Date;
            return date.Add(existingValue.Value.TimeOfDay);
        }

        var baseDate = (selectedDate ?? DateTime.Today).Date;
        var now = DateTime.Now;
        return new DateTime(baseDate.Year, baseDate.Month, baseDate.Day, now.Hour, now.Minute, now.Second);
    }

    public static string FormatDisplay(DateTime value) =>
        value.ToString(DisplayFormat, CultureInfo.InvariantCulture);

    public static string FormatDateOnly(DateTime value) =>
        value.ToString(DisplayDateFormat, CultureInfo.InvariantCulture);

    public static string FormatShortDateOnly(DateTime value) =>
        value.ToString(DisplayShortDateFormat, CultureInfo.InvariantCulture);

    public static string FormatTimeOnly(DateTime value) =>
        HasMeaningfulTime(value)
            ? value.ToString(DisplayTimeFormat, CultureInfo.InvariantCulture)
            : string.Empty;

    public static string FormatGridDateTime(DateTime value) =>
        HasMeaningfulTime(value)
            ? FormatDisplay(value)
            : FormatShortDateOnly(value);

    public static bool TryParse(string? text, out DateTime value)
    {
        value = DateTime.Today;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (DateTime.TryParseExact(
                text.Trim(),
                ParseFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out value))
        {
            return true;
        }

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out value) ||
               DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out value);
    }

    public static DateTime? TryParseNullable(string? text) =>
        TryParse(text, out var value) ? value : null;

    public static bool HasMeaningfulTime(DateTime value) =>
        value.TimeOfDay != TimeSpan.Zero;

    public static DateTime ResolveLedgerDateTime(
        DataRow row,
        string documentDateColumn,
        DateTime? fallback = null)
    {
        if (TryReadColumn(row, documentDateColumn, out var documentDate))
        {
            return documentDate;
        }

        if (TryReadColumn(row, "postedOn", out var postedOn))
        {
            return postedOn;
        }

        return fallback ?? DateTime.Now;
    }

    public static DateTime ResolvePaymentDateTime(DataRow row, string paymentDateColumn, DateTime documentFallback)
    {
        if (TryReadColumn(row, paymentDateColumn, out var paymentDate))
        {
            return HasMeaningfulTime(paymentDate) ? paymentDate : paymentDate.Date.Add(documentFallback.TimeOfDay);
        }

        return documentFallback;
    }

    public static DateTime ResolveDocumentPaymentLedgerDate(
        DocumentPaymentRecord payment,
        DateTime documentFallback)
    {
        if (payment.IsCheque)
        {
            var chequeAt = payment.CreditDate
                ?? payment.ChequeExpectedCreditDate
                ?? payment.PaymentDate;
            return AlignPaymentDateTime(chequeAt, documentFallback);
        }

        if (payment.PaymentDate != default)
        {
            return AlignPaymentDateTime(payment.PaymentDate, documentFallback);
        }

        return documentFallback;
    }

    private static DateTime AlignPaymentDateTime(DateTime paymentDate, DateTime documentFallback) =>
        HasMeaningfulTime(paymentDate)
            ? paymentDate
            : paymentDate.Date.Add(documentFallback.TimeOfDay);

    public static bool TryReadColumn(DataRow row, string column, out DateTime value)
    {
        value = DateTime.Today;
        if (!row.Table.Columns.Contains(column))
        {
            return false;
        }

        return TryParse(row[column]?.ToString(), out value);
    }
}
