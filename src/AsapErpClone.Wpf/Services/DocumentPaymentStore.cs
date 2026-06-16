using System.Globalization;
using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class DocumentPaymentStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _filePath;

    public DocumentPaymentStore(string appName = "AsapErpClone")
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            appName,
            "Data");
        Directory.CreateDirectory(root);
        _filePath = Path.Combine(root, "document-payments.json");
    }

    public IReadOnlyList<DocumentPaymentRecord> LoadAll()
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(_filePath);
            return JsonSerializer.Deserialize<List<DocumentPaymentRecord>>(stream, SerializerOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public void SaveAll(IEnumerable<DocumentPaymentRecord> payments)
    {
        var json = JsonSerializer.Serialize(payments.ToList(), SerializerOptions);
        File.WriteAllText(_filePath, json);
    }

    public string GeneratePaymentId()
    {
        var year = DateTime.Now.Year;
        var prefix = $"PS-{year}-";
        var max = LoadAll()
            .Where(item => item.PaymentId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(item =>
            {
                var suffix = item.PaymentId[prefix.Length..];
                return int.TryParse(suffix, out var number) ? number : 0;
            })
            .DefaultIfEmpty(0)
            .Max();
        return $"{prefix}{(max + 1):D4}";
    }

    public DocumentPaymentRecord Add(DocumentPaymentRecord payment)
    {
        var all = LoadAll().ToList();
        if (string.IsNullOrWhiteSpace(payment.PaymentId))
        {
            payment.PaymentId = GeneratePaymentId();
        }

        payment.RecordedAt = DateTime.Now;
        payment.Status = "Pending";
        all.Add(payment);
        SaveAll(all);
        return payment;
    }

    public DocumentPaymentRecord AddApprovedPayment(DocumentPaymentRecord payment)
    {
        var all = LoadAll().ToList();
        if (string.IsNullOrWhiteSpace(payment.PaymentId))
        {
            payment.PaymentId = GeneratePaymentId();
        }

        payment.RecordedAt = DateTime.Now;
        payment.ApprovedAt = DateTime.Now;
        payment.Status = "Approved";
        all.Add(payment);
        SaveAll(all);
        return payment;
    }

    public void Update(DocumentPaymentRecord payment)
    {
        var all = LoadAll().ToList();
        var index = all.FindIndex(item =>
            item.PaymentId.Equals(payment.PaymentId, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return;
        }

        all[index] = payment;
        SaveAll(all);
    }

    public DocumentPaymentRecord? GetById(string paymentId) =>
        LoadAll().FirstOrDefault(item =>
            item.PaymentId.Equals(paymentId, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<DocumentPaymentRecord> GetForDocument(string documentType, string documentNo) =>
        LoadAll()
            .Where(item =>
                item.DocumentType.Equals(documentType, StringComparison.OrdinalIgnoreCase) &&
                item.DocumentNo.Equals(documentNo, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.RecordedAt)
            .ToList();

    public DocumentPaymentRecord? GetLatestPending(string documentType, string documentNo) =>
        GetForDocument(documentType, documentNo)
            .FirstOrDefault(item => item.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase));

    public DocumentPaymentRecord? GetLatestPendingCheque(string documentType, string documentNo) =>
        GetForDocument(documentType, documentNo)
            .FirstOrDefault(item =>
                item.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase) &&
                item.IsCheque);

    public DocumentPaymentRecord? FindChequePayment(string chequeNumber, string? excludePaymentId = null)
    {
        if (string.IsNullOrWhiteSpace(chequeNumber))
        {
            return null;
        }

        var normalized = chequeNumber.Trim();
        return LoadAll().FirstOrDefault(item =>
            item.IsCheque &&
            !string.IsNullOrWhiteSpace(item.ChequeNumber) &&
            item.ChequeNumber.Trim().Equals(normalized, StringComparison.OrdinalIgnoreCase) &&
            !item.Status.Equals("Rejected", StringComparison.OrdinalIgnoreCase) &&
            (excludePaymentId is null ||
             !item.PaymentId.Equals(excludePaymentId, StringComparison.OrdinalIgnoreCase)));
    }

    public bool IsChequeNumberInUse(string chequeNumber, string? excludePaymentId = null) =>
        FindChequePayment(chequeNumber, excludePaymentId) is not null;

    public static string FormatChequeDuplicateMessage(string chequeNumber, DocumentPaymentRecord existingPayment) =>
        $"Cheque number \"{chequeNumber.Trim()}\" is already recorded on payment {existingPayment.PaymentId} " +
        $"({existingPayment.DocumentType} {existingPayment.DocumentNo}, {existingPayment.Status}).";

    public decimal SumApprovedAmount(string documentType, string documentNo) =>
        GetForDocument(documentType, documentNo)
            .Where(item => item.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase))
            .Sum(item => item.Amount);

    public static string SaleDocumentType => "Sale";

    public static string PurchaseDocumentType => "Purchase";

    public static string ContactOpeningDocumentType => "ContactOpening";
}
