-- Select the target application database in SSMS before running this script.
IF DB_ID() <= 4 THROW 50000, 'Select the application database first.', 1;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.ServiceDevices', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ServiceDevices (
        Id int IDENTITY PRIMARY KEY,
        Name nvarchar(80) NOT NULL,
        Active bit NOT NULL,
        UNIQUE (Name)
    );
END;
IF OBJECT_ID(N'dbo.CityCorrections', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CityCorrections (
        Id int IDENTITY PRIMARY KEY,
        Heard nvarchar(120) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE,
        CityId int NOT NULL CHECK (CityId > 0),
        InSentences bit NOT NULL DEFAULT 0,
        UpdatedUtc datetime2(0) NOT NULL DEFAULT SYSUTCDATETIME()
    );
END;
COMMIT;
