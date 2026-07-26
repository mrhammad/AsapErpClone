using System.Text.Json;

using Microsoft.Data.SqlClient;

using AsapErpClone.Wpf.Models;



namespace AsapErpClone.Wpf.Services;



public interface IDocumentPaymentRepository

{

    IReadOnlyList<DocumentPaymentRecord> LoadAll();

    void SaveAll(IEnumerable<DocumentPaymentRecord> payments);

    string GeneratePaymentId();

}



public sealed class DocumentPaymentStore : IDocumentPaymentRepository

{

    private const string SqlVersionScope = "document-payments";

    private static readonly JsonSerializerOptions SerializerOptions = new()

    {

        PropertyNameCaseInsensitive = true,

        WriteIndented = true

    };



    private static readonly object PaymentCacheLock = new();

    private static IReadOnlyList<DocumentPaymentRecord>? _cachedPayments;



    private readonly DataPersistenceOptions _options;

    private long _sqlSnapshotVersion;



    static DocumentPaymentStore()

    {

        DataChangeBus.Changed += scope =>

        {

            if (scope.Equals("document-payments", StringComparison.OrdinalIgnoreCase))

            {

                InvalidateCache();

            }

        };

    }



    public DocumentPaymentStore(string appName = "AsapErpClone")

    {

        _options = DataPersistenceRuntime.Options;

        _ = appName;

    }



    public IReadOnlyList<DocumentPaymentRecord> LoadAll()

    {

        lock (PaymentCacheLock)

        {

            if (_cachedPayments is not null)

            {

                return _cachedPayments;

            }



            EnsureSqlAvailable();

            var loaded = LoadAllFromSql();

            _cachedPayments = loaded;

            return loaded;

        }

    }



    private static void InvalidateCache()

    {

        lock (PaymentCacheLock)

        {

            _cachedPayments = null;

        }

    }



    public void SaveAll(IEnumerable<DocumentPaymentRecord> payments)

    {

        EnsureSqlAvailable();

        var materialized = payments.ToList();

        SaveAllToSql(materialized);

        InvalidateCache();

        DataChangeBus.Publish("document-payments");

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

        EnsureNoDuplicateChequeOrBankTransfer(payment);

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

        EnsureNoDuplicateChequeOrBankTransfer(payment);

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

            !item.Status.Equals("Rejected", StringComparison.OrdinalIgnoreCase) &&

            MatchesInstrument(item.ChequeNumber, item.ReferenceNo, normalized) &&

            (excludePaymentId is null ||

             !item.PaymentId.Equals(excludePaymentId, StringComparison.OrdinalIgnoreCase)));

    }



    public DocumentPaymentRecord? FindBankTransferPayment(string referenceNo, string? excludePaymentId = null)

    {

        if (string.IsNullOrWhiteSpace(referenceNo))

        {

            return null;

        }



        var normalized = referenceNo.Trim();

        return LoadAll().FirstOrDefault(item =>

            IsBankTransferMethod(item.PaymentMethod) &&

            !item.Status.Equals("Rejected", StringComparison.OrdinalIgnoreCase) &&

            !string.IsNullOrWhiteSpace(item.ReferenceNo) &&

            item.ReferenceNo.Trim().Equals(normalized, StringComparison.OrdinalIgnoreCase) &&

            (excludePaymentId is null ||

             !item.PaymentId.Equals(excludePaymentId, StringComparison.OrdinalIgnoreCase)));

    }



    public DocumentPaymentRecord? FindDuplicateChequeOrBankTransfer(

        string paymentMethod,

        string? chequeNumber,

        string? referenceNo,

        string? excludePaymentId = null)

    {

        if (IsChequeMethod(paymentMethod))

        {

            var instrument = FirstNonEmpty(chequeNumber, referenceNo);

            return FindChequePayment(instrument, excludePaymentId);

        }



        if (IsBankTransferMethod(paymentMethod))

        {

            return FindBankTransferPayment(referenceNo, excludePaymentId);

        }



        return null;

    }



    public void EnsureNoDuplicateChequeOrBankTransfer(DocumentPaymentRecord payment)

    {

        var duplicate = FindDuplicateChequeOrBankTransfer(

            payment.PaymentMethod,

            payment.ChequeNumber,

            payment.ReferenceNo,

            payment.PaymentId);

        if (duplicate is null)

        {

            return;

        }



        if (IsChequeMethod(payment.PaymentMethod))

        {

            var instrument = FirstNonEmpty(payment.ChequeNumber, payment.ReferenceNo);

            throw new InvalidOperationException(FormatChequeDuplicateMessage(instrument, duplicate));

        }



        throw new InvalidOperationException(

            FormatBankTransferDuplicateMessage(payment.ReferenceNo, duplicate));

    }



    public bool IsChequeNumberInUse(string chequeNumber, string? excludePaymentId = null) =>

        FindChequePayment(chequeNumber, excludePaymentId) is not null;



    public static bool IsChequeMethod(string? paymentMethod) =>

        !string.IsNullOrWhiteSpace(paymentMethod) &&

        paymentMethod.Contains("cheque", StringComparison.OrdinalIgnoreCase);



    public static bool IsBankTransferMethod(string? paymentMethod) =>

        !string.IsNullOrWhiteSpace(paymentMethod) &&

        paymentMethod.Contains("bank transfer", StringComparison.OrdinalIgnoreCase);



    public static string FormatChequeDuplicateMessage(string chequeNumber, DocumentPaymentRecord existingPayment) =>

        $"Cheque number \"{chequeNumber.Trim()}\" is already recorded on payment {existingPayment.PaymentId} " +

        $"({existingPayment.DocumentType} {existingPayment.DocumentNo}, {existingPayment.Status}).";



    public static string FormatBankTransferDuplicateMessage(string referenceNo, DocumentPaymentRecord existingPayment) =>

        $"Bank transfer reference \"{referenceNo.Trim()}\" is already recorded on payment {existingPayment.PaymentId} " +

        $"({existingPayment.DocumentType} {existingPayment.DocumentNo}, {existingPayment.Status}).";



    private static bool MatchesInstrument(string chequeNumber, string referenceNo, string normalized) =>

        (!string.IsNullOrWhiteSpace(chequeNumber) &&

         chequeNumber.Trim().Equals(normalized, StringComparison.OrdinalIgnoreCase)) ||

        (!string.IsNullOrWhiteSpace(referenceNo) &&

         referenceNo.Trim().Equals(normalized, StringComparison.OrdinalIgnoreCase));



    private static string FirstNonEmpty(params string?[] values) =>

        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;


    public decimal SumApprovedAmount(string documentType, string documentNo) =>

        GetForDocument(documentType, documentNo)

            .Where(item => item.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase))

            .Sum(item => item.Amount);



    public static string SaleDocumentType => "Sale";



    public static string PurchaseDocumentType => "Purchase";



    public static string ContactOpeningDocumentType => "ContactOpening";



    private void EnsureSqlAvailable()

    {

        if (!SqlPersistenceHelpers.CanUseSql(_options))

        {

            throw new InvalidOperationException(

                "SQL Server is required to save payments. Configure a valid sqlConnectionString.");

        }

    }



    private IReadOnlyList<DocumentPaymentRecord> LoadAllFromSql()

    {

        EnsureSqlTable();

        var list = new List<DocumentPaymentRecord>();

        using var connection = SqlPersistenceHelpers.CreateConnection(_options);

        connection.Open();

        SqlPersistenceHelpers.EnsureDataVersionTable(connection);

        using var command = connection.CreateCommand();

        command.CommandText = "SELECT [PayloadJson] FROM [dbo].[DocumentPayments] ORDER BY [RecordedAt], [PaymentId]";

        {

            using var reader = command.ExecuteReader();

            while (reader.Read())

            {

                var payload = reader.IsDBNull(0)

                    ? string.Empty

                    : Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

                if (string.IsNullOrWhiteSpace(payload))

                {

                    continue;

                }



                var row = JsonSerializer.Deserialize<DocumentPaymentRecord>(payload, SerializerOptions);

                if (row is not null)

                {

                    list.Add(row);

                }

            }

        }



        using var versionCommand = connection.CreateCommand();

        versionCommand.CommandText = @"

SELECT [VersionNo]

FROM [dbo].[DataVersionState]

WHERE [ScopeKey] = @scopeKey";

        versionCommand.Parameters.AddWithValue("@scopeKey", SqlVersionScope);

        var version = versionCommand.ExecuteScalar();

        _sqlSnapshotVersion = version is null or DBNull ? 0L : Convert.ToInt64(version);



        return list;

    }



    private void SaveAllToSql(IReadOnlyList<DocumentPaymentRecord> payments)

    {

        EnsureSqlTable();

        using var connection = SqlPersistenceHelpers.CreateConnection(_options);

        connection.Open();

        SqlPersistenceHelpers.EnsureDataVersionTable(connection);

        using var transaction = connection.BeginTransaction();

        SqlPersistenceHelpers.AcquireAppLock(connection, transaction, "document-payments");

        var currentVersion = SqlPersistenceHelpers.ReadDataVersion(connection, transaction, SqlVersionScope, lockForUpdate: true);



        using (var deleteCommand = connection.CreateCommand())

        {

            deleteCommand.Transaction = transaction;

            deleteCommand.CommandText = "DELETE FROM [dbo].[DocumentPayments]";

            deleteCommand.ExecuteNonQuery();

        }



        if (payments.Count > 0)

        {

            using var insertCommand = connection.CreateCommand();

            insertCommand.Transaction = transaction;

            insertCommand.CommandText = @"

INSERT INTO [dbo].[DocumentPayments] (

    [PaymentId], [DocumentType], [DocumentNo], [Status], [RecordedAt], [Amount], [PayloadJson])

VALUES (

    @paymentId, @documentType, @documentNo, @status, @recordedAt, @amount, @payloadJson)";

            insertCommand.Parameters.Add(new SqlParameter("@paymentId", string.Empty));

            insertCommand.Parameters.Add(new SqlParameter("@documentType", string.Empty));

            insertCommand.Parameters.Add(new SqlParameter("@documentNo", string.Empty));

            insertCommand.Parameters.Add(new SqlParameter("@status", string.Empty));

            insertCommand.Parameters.Add(new SqlParameter("@recordedAt", DateTime.MinValue));

            insertCommand.Parameters.Add(new SqlParameter("@amount", 0m));

            insertCommand.Parameters.Add(new SqlParameter("@payloadJson", string.Empty));



            foreach (var payment in payments)

            {

                insertCommand.Parameters["@paymentId"].Value = payment.PaymentId ?? string.Empty;

                insertCommand.Parameters["@documentType"].Value = payment.DocumentType ?? string.Empty;

                insertCommand.Parameters["@documentNo"].Value = payment.DocumentNo ?? string.Empty;

                insertCommand.Parameters["@status"].Value = payment.Status ?? string.Empty;

                insertCommand.Parameters["@recordedAt"].Value = payment.RecordedAt;

                insertCommand.Parameters["@amount"].Value = payment.Amount;

                insertCommand.Parameters["@payloadJson"].Value = JsonSerializer.Serialize(payment, SerializerOptions);

                insertCommand.ExecuteNonQuery();

            }

        }



        SqlPersistenceHelpers.UpsertDataVersion(connection, transaction, SqlVersionScope, currentVersion + 1);

        transaction.Commit();

        _sqlSnapshotVersion = currentVersion + 1;

    }



    private void EnsureSqlTable()

    {

        using var connection = SqlPersistenceHelpers.CreateConnection(_options);

        connection.Open();

        SqlPersistenceHelpers.EnsureCustomTable(connection, "DocumentPayments", @"

IF OBJECT_ID(N'[dbo].[DocumentPayments]', N'U') IS NULL

BEGIN

    CREATE TABLE [dbo].[DocumentPayments](

        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,

        [PaymentId] NVARCHAR(120) NOT NULL,

        [DocumentType] NVARCHAR(80) NOT NULL,

        [DocumentNo] NVARCHAR(120) NOT NULL,

        [Status] NVARCHAR(40) NOT NULL,

        [RecordedAt] DATETIME2 NOT NULL,

        [Amount] DECIMAL(18,4) NOT NULL,

        [PayloadJson] NVARCHAR(MAX) NOT NULL

    );

    CREATE UNIQUE INDEX UX_DocumentPayments_PaymentId ON [dbo].[DocumentPayments]([PaymentId]);

    CREATE INDEX IX_DocumentPayments_Doc ON [dbo].[DocumentPayments]([DocumentType], [DocumentNo], [RecordedAt]);

END");

    }

}


