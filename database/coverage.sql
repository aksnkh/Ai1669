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
COMMIT;
