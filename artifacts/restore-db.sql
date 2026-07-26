USE [master];
GO
ALTER DATABASE [AsapErpClone] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
GO
RESTORE DATABASE [AsapErpClone]
FROM DISK = N'D:\ASAP\ERP\AsapErpClone.bak'
WITH REPLACE,
     MOVE N'AsapErpClone' TO N'C:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\MSSQL\DATA\AsapErpClone.mdf',
     MOVE N'AsapErpClone_log' TO N'C:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\MSSQL\DATA\AsapErpClone_log.ldf',
     STATS = 10;
GO
ALTER DATABASE [AsapErpClone] SET MULTI_USER;
GO
SELECT name, state_desc, recovery_model_desc FROM sys.databases WHERE name = N'AsapErpClone';
GO
