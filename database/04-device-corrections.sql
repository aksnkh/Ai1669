-- Execute once in Ai1669 after 03-city-coverage.sql. Safe to rerun.
IF DB_ID() <= 4 OR OBJECT_ID(N'dbo.CityDeviceCoverage',N'U') IS NULL
    THROW 50120, 'Select Ai1669 and run 03-city-coverage.sql first.', 1;
IF OBJECT_ID(N'dbo.DeviceCorrections',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DeviceCorrections (
        Id int IDENTITY PRIMARY KEY,
        Heard nvarchar(120) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE,
        DeviceId int NOT NULL REFERENCES dbo.ServiceDevices(Id) ON DELETE CASCADE,
        InSentences bit NOT NULL DEFAULT 0
    );
END;
SELECT COUNT(*) AS DeviceCorrections FROM dbo.DeviceCorrections;
