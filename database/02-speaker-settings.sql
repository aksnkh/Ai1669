-- Run manually in the application database before starting Stream620.
IF DB_ID() <= 4 OR OBJECT_ID(N'dbo.ServiceDevices', N'U') IS NULL
    THROW 50000, 'Select the initialized Ai1669 database.', 1;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.SpeakerSettings', N'U') IS NULL
    CREATE TABLE dbo.SpeakerSettings (
        Id tinyint PRIMARY KEY CHECK (Id = 1),
        Voice varchar(12) COLLATE Latin1_General_100_BIN2 NOT NULL CHECK (Voice IN ('nova','shimmer','onyx')),
        Speed decimal(3,2) NOT NULL CHECK (Speed BETWEEN 0.75 AND 1.50),
        RandomPerCall bit NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM dbo.SpeakerSettings WHERE Id = 1)
    INSERT dbo.SpeakerSettings VALUES (1,'nova',1.18,0);
COMMIT;
SELECT * FROM dbo.SpeakerSettings;
