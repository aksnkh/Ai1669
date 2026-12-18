-- SQL Server Enterprise. Run manually in SSMS, only if a database is needed.
USE [master];
GO
IF DB_ID(N'Ai1669') IS NULL
    EXEC(N'CREATE DATABASE [Ai1669]');
GO
SELECT name, state_desc FROM sys.databases WHERE name = N'Ai1669';
