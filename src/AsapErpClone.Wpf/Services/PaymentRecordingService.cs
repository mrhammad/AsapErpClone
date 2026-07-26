using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PaymentRecordingService
{
    private readonly DocumentPaymentStore _paymentStore;

    public PaymentRecordingService(DocumentPaymentStore paymentStore)
    {
        _paymentStore = paymentStore;
    }

    public DocumentPaymentRecord RecordPendingPayment(
        string documentType,
        DataRow documentRow,
        string documentNoColumn,
        string partyColumn,
        string totalColumn,
        decimal amount,
        DateTime paymentDate,
        string paymentMethod,
        string paymentAccount,
        string referenceNo,
        string notes,
        string? chequeNumber,
        string? chequeBankName,
        DateTime? chequeExpectedCreditDate)
    {
        var partyName = ReadText(documentRow, partyColumn);
        var walkInError = WalkInCustomerPaymentRules.TryValidate(partyName, paymentMethod);
        if (!string.IsNullOrWhiteSpace(walkInError))
        {
            throw new InvalidOperationException(walkInError);
        }

        var resolvedChequeNumber = DocumentPaymentStore.IsChequeMethod(paymentMethod)
            ? FirstNonEmpty(chequeNumber, referenceNo)
            : chequeNumber ?? string.Empty;

        var duplicate = _paymentStore.FindDuplicateChequeOrBankTransfer(
            paymentMethod,
            resolvedChequeNumber,
            referenceNo);
        if (duplicate is not null)
        {
            throw new InvalidOperationException(
                DocumentPaymentStore.IsChequeMethod(paymentMethod)
                    ? DocumentPaymentStore.FormatChequeDuplicateMessage(
                        FirstNonEmpty(resolvedChequeNumber, referenceNo),
                        duplicate)
                    : DocumentPaymentStore.FormatBankTransferDuplicateMessage(referenceNo, duplicate));
        }

        var payment = new DocumentPaymentRecord
        {
            DocumentType = documentType,
            DocumentNo = ReadText(documentRow, documentNoColumn),
            PartyName = partyName,
            Amount = amount,
            PaymentDate = paymentDate,
            PaymentMethod = paymentMethod,
            PaymentAccount = paymentAccount,
            ReferenceNo = referenceNo,
            Notes = notes,
            ChequeNumber = resolvedChequeNumber,
            ChequeBankName = chequeBankName ?? string.Empty,
            ChequeExpectedCreditDate = chequeExpectedCreditDate
        };

        _paymentStore.Add(payment);
        EnsurePendingColumn(documentRow);
        documentRow["pendingPaymentId"] = payment.PaymentId;
        AppendPaymentNote(documentRow, payment, isPending: true);
        return payment;
    }

    public DocumentPaymentRecord RecordPendingContactOpeningPayment(
        string documentKey,
        string partyName,
        DataRow contactRow,
        decimal amount,
        DateTime paymentDate,
        string paymentMethod,
        string paymentAccount,
        string referenceNo,
        string notes,
        string? chequeNumber,
        string? chequeBankName,
        DateTime? chequeExpectedCreditDate,
        string contactRole = "")
    {
        var resolvedChequeNumber = DocumentPaymentStore.IsChequeMethod(paymentMethod)
            ? FirstNonEmpty(chequeNumber, referenceNo)
            : chequeNumber ?? string.Empty;

        var duplicate = _paymentStore.FindDuplicateChequeOrBankTransfer(
            paymentMethod,
            resolvedChequeNumber,
            referenceNo);
        if (duplicate is not null)
        {
            throw new InvalidOperationException(
                DocumentPaymentStore.IsChequeMethod(paymentMethod)
                    ? DocumentPaymentStore.FormatChequeDuplicateMessage(
                        FirstNonEmpty(resolvedChequeNumber, referenceNo),
                        duplicate)
                    : DocumentPaymentStore.FormatBankTransferDuplicateMessage(referenceNo, duplicate));
        }

        var payment = new DocumentPaymentRecord
        {
            DocumentType = DocumentPaymentStore.ContactOpeningDocumentType,
            DocumentNo = documentKey,
            PartyName = partyName,
            ContactRole = contactRole,
            Amount = amount,
            PaymentDate = paymentDate,
            PaymentMethod = paymentMethod,
            PaymentAccount = paymentAccount,
            ReferenceNo = referenceNo,
            Notes = notes,
            ChequeNumber = resolvedChequeNumber,
            ChequeBankName = chequeBankName ?? string.Empty,
            ChequeExpectedCreditDate = chequeExpectedCreditDate
        };

        _paymentStore.Add(payment);
        AppendContactPaymentNote(contactRow, payment, isPending: true);
        return payment;
    }

    public string? ApproveContactOpeningPayment(
        DocumentPaymentRecord payment,
        PaymentApprovalResult approval,
        DataRow contactRow,
        Func<DocumentPaymentRecord, string?>? postJournal = null)
    {
        payment.Status = "Approved";
        payment.ApprovedAt = DateTime.Now;
        payment.CreditDate = approval.CreditDate;
        payment.ApprovalNotes = approval.ApprovalNotes;
        payment.Wht = approval.Wht;
        payment.AdvanceTax = approval.AdvanceTax;
        payment.BankCharges = approval.BankCharges;
        payment.OtherDeduction = approval.OtherDeduction;
        _paymentStore.Update(payment);
        AppendContactPaymentNote(contactRow, payment, isPending: false);
        return postJournal?.Invoke(payment);
    }

    public void RejectContactOpeningPayment(DocumentPaymentRecord payment, DataRow contactRow)
    {
        payment.Status = "Rejected";
        payment.ApprovedAt = DateTime.Now;
        _paymentStore.Update(payment);

        var existingNotes = ReadText(contactRow, "notes");
        var note = $"Opening balance payment {payment.Amount:0.00} ({payment.PaymentId}) rejected on {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
        contactRow["notes"] = string.IsNullOrWhiteSpace(existingNotes)
            ? note
            : $"{existingNotes}{Environment.NewLine}{note}";
    }

    public string? ApprovePayment(
        DocumentPaymentRecord payment,
        PaymentApprovalResult approval,
        DataRow documentRow,
        string totalColumn,
        Func<DocumentPaymentRecord, string?>? postJournal = null)
    {
        payment.Status = "Approved";
        payment.ApprovedAt = DateTime.Now;
        payment.CreditDate = approval.CreditDate;
        payment.ApprovalNotes = approval.ApprovalNotes;
        payment.Wht = approval.Wht;
        payment.AdvanceTax = approval.AdvanceTax;
        payment.BankCharges = approval.BankCharges;
        payment.OtherDeduction = approval.OtherDeduction;
        _paymentStore.Update(payment);

        ApplyApprovedTotals(documentRow, payment.DocumentType, payment.DocumentNo, totalColumn);

        if (documentRow.Table.Columns.Contains("pendingPaymentId"))
        {
            documentRow["pendingPaymentId"] = string.Empty;
        }

        AppendPaymentNote(documentRow, payment, isPending: false);

        return postJournal?.Invoke(payment);
    }

    public void RejectPayment(DocumentPaymentRecord payment, DataRow documentRow)
    {
        payment.Status = "Rejected";
        payment.ApprovedAt = DateTime.Now;
        _paymentStore.Update(payment);

        if (documentRow.Table.Columns.Contains("pendingPaymentId") &&
            ReadText(documentRow, "pendingPaymentId").Equals(payment.PaymentId, StringComparison.OrdinalIgnoreCase))
        {
            documentRow["pendingPaymentId"] = string.Empty;
        }

        var existingNotes = ReadText(documentRow, "notes");
        var note = $"Payment {payment.Amount:0.00} ({payment.PaymentId}) rejected on {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
        documentRow["notes"] = string.IsNullOrWhiteSpace(existingNotes)
            ? note
            : $"{existingNotes}{Environment.NewLine}{note}";
    }

    public void ApplyApprovedTotals(DataRow documentRow, string documentType, string documentNo, string totalColumn)
    {
        var documentPayments = _paymentStore.GetForDocument(documentType, documentNo);
        ApplyApprovedTotals(documentRow, documentType, documentNo, totalColumn, documentPayments);
    }

    public void ApplyApprovedTotals(
        DataRow documentRow,
        string documentType,
        string documentNo,
        string totalColumn,
        IReadOnlyList<DocumentPaymentRecord> documentPayments)
    {
        var approvedTotal = documentPayments
            .Where(item => item.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase))
            .Sum(item => item.Amount);
        var documentTotal = ReadDecimal(documentRow, totalColumn, 0);

        if (documentRow.Table.Columns.Contains("addPayment"))
        {
            documentRow["addPayment"] = approvedTotal > 0 ? "true" : "false";
        }

        if (documentRow.Table.Columns.Contains("paymentAmount"))
        {
            documentRow["paymentAmount"] = approvedTotal.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (documentRow.Table.Columns.Contains("paymentStatus"))
        {
            var returnedAmount = documentRow.Table.Columns.Contains(InvoiceReturnBalanceService.ReturnedAmountColumn)
                ? ReadDecimal(documentRow, InvoiceReturnBalanceService.ReturnedAmountColumn, 0)
                : 0m;
            documentRow["paymentStatus"] = InvoiceReturnBalanceService.ResolvePaymentStatus(
                documentTotal,
                approvedTotal,
                returnedAmount);
        }

        var latestApproved = documentPayments
            .FirstOrDefault(item => item.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase));
        if (latestApproved is not null)
        {
            if (documentRow.Table.Columns.Contains("paymentMethod"))
            {
                documentRow["paymentMethod"] = latestApproved.PaymentMethod;
            }

            if (documentRow.Table.Columns.Contains("paymentAccount"))
            {
                documentRow["paymentAccount"] = latestApproved.PaymentAccount;
            }

            if (documentRow.Table.Columns.Contains("paymentReferenceNo"))
            {
                documentRow["paymentReferenceNo"] = latestApproved.DisplayReference;
            }

            if (documentRow.Table.Columns.Contains("paymentDate"))
            {
                documentRow["paymentDate"] = TransactionDateTimeHelper.ToStorage(latestApproved.PaymentDate);
            }
        }
    }

    private static void EnsurePendingColumn(DataRow row)
    {
        if (!row.Table.Columns.Contains("pendingPaymentId"))
        {
            row.Table.Columns.Add("pendingPaymentId", typeof(string));
        }
    }

    private static void AppendContactPaymentNote(DataRow row, DocumentPaymentRecord payment, bool isPending)
    {
        if (!row.Table.Columns.Contains("notes"))
        {
            return;
        }

        var existingNotes = ReadText(row, "notes");
        var statusLabel = isPending ? "submitted for approval" : "approved";
        var note = $"Opening balance payment {payment.Amount:0.00} {statusLabel} on {TransactionDateTimeHelper.ToStorage(payment.PaymentDate)} ({payment.PaymentId})";
        if (!string.IsNullOrWhiteSpace(payment.Notes))
        {
            note += $" — {payment.Notes}";
        }

        if (payment.IsCheque)
        {
            note += $" | Cheque {payment.ChequeNumber} / {payment.ChequeBankName}";
        }

        row["notes"] = string.IsNullOrWhiteSpace(existingNotes)
            ? note
            : $"{existingNotes}{Environment.NewLine}{note}";
    }

    private static void AppendPaymentNote(DataRow row, DocumentPaymentRecord payment, bool isPending)
    {
        if (!row.Table.Columns.Contains("notes"))
        {
            return;
        }

        var existingNotes = ReadText(row, "notes");
        var statusLabel = isPending ? "submitted for approval" : "approved";
        var note = $"Payment {payment.Amount:0.00} {statusLabel} on {TransactionDateTimeHelper.ToStorage(payment.PaymentDate)} ({payment.PaymentId})";
        if (!string.IsNullOrWhiteSpace(payment.Notes))
        {
            note += $" — {payment.Notes}";
        }

        if (payment.IsCheque)
        {
            note += $" | Cheque {payment.ChequeNumber} / {payment.ChequeBankName}";
        }

        row["notes"] = string.IsNullOrWhiteSpace(existingNotes)
            ? note
            : $"{existingNotes}{Environment.NewLine}{note}";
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

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        return decimal.TryParse(row[column]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;
}
