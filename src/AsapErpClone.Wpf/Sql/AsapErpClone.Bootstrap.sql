IF DB_ID(N'AsapErpClone') IS NULL
    CREATE DATABASE [AsapErpClone];
GO

USE [AsapErpClone];
GO

IF OBJECT_ID(N'[dbo].[DocumentLines]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DocumentLines](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StorageFile] NVARCHAR(200) NOT NULL,
        [DocumentNo] NVARCHAR(120) NOT NULL,
        [LineNo] INT NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE INDEX IX_DocumentLines_Storage_Doc ON [dbo].[DocumentLines]([StorageFile], [DocumentNo], [LineNo]);
END;
GO

IF OBJECT_ID(N'[dbo].[StockMovementLines]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[StockMovementLines](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StorageFile] NVARCHAR(200) NOT NULL,
        [DocumentNo] NVARCHAR(120) NOT NULL,
        [LineNo] INT NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE INDEX IX_StockMovementLines_Storage_Doc ON [dbo].[StockMovementLines]([StorageFile], [DocumentNo], [LineNo]);
END;
GO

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
END;
GO

IF OBJECT_ID(N'[dbo].[LoadFormInvoices]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[LoadFormInvoices](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [LoadFormNo] NVARCHAR(120) NOT NULL,
        [InvoiceNo] NVARCHAR(120) NOT NULL,
        [LineNo] INT NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE INDEX IX_LoadFormInvoices_LoadFormNo ON [dbo].[LoadFormInvoices]([LoadFormNo], [LineNo]);
    CREATE INDEX IX_LoadFormInvoices_InvoiceNo ON [dbo].[LoadFormInvoices]([InvoiceNo]);
END;
GO

IF OBJECT_ID(N'[dbo].[MigrationMarkers]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MigrationMarkers](
        [MarkerKey] NVARCHAR(120) NOT NULL PRIMARY KEY,
        [MarkerValue] NVARCHAR(400) NULL,
        [UpdatedAt] DATETIME2 NOT NULL
    );
END;
GO

-- Expiry alert settings (single-row module table). Seeded for every fresh database.
IF OBJECT_ID(N'[dbo].[mod_settings_expiry_alerts]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[mod_settings_expiry_alerts](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [warningDays] NVARCHAR(MAX) NULL
    );
END;
GO

IF OBJECT_ID(N'[dbo].[mod_settings_expiry_alerts]', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM [dbo].[mod_settings_expiry_alerts])
BEGIN
    INSERT INTO [dbo].[mod_settings_expiry_alerts] ([warningDays])
    VALUES (N'30 days');
END;
GO
