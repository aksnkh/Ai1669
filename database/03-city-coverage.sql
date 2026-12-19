-- Run in the selected application database in SSMS after coverage.sql.
-- SQL Server 2016 SP1 or later. No changes to existing city IDs or corrections.
SET XACT_ABORT ON;
IF DB_ID() <= 4 OR OBJECT_ID(N'dbo.ServiceDevices',N'U') IS NULL
    OR OBJECT_ID(N'dbo.CityCorrections',N'U') IS NULL
    THROW 50100, 'Select the initialized application database.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.ServiceCities',N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.ServiceCities (
            Id int IDENTITY PRIMARY KEY,
            Name nvarchar(60) NOT NULL UNIQUE CHECK (LEN(LTRIM(RTRIM(Name))) > 0),
            Active bit NOT NULL
        );
        -- Ordered inserts preserve the IDs used by the original phone pilot.
        INSERT dbo.ServiceCities(Name,Active) VALUES(N'بندرعباس',1);
        INSERT dbo.ServiceCities(Name,Active) VALUES(N'تهران',1);
        INSERT dbo.ServiceCities(Name,Active) VALUES(N'شیراز',0);
    END;
    IF OBJECT_ID(N'dbo.CityDeviceCoverage',N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.CityDeviceCoverage (
            CityId int NOT NULL REFERENCES dbo.ServiceCities(Id) ON DELETE CASCADE,
            DeviceId int NOT NULL REFERENCES dbo.ServiceDevices(Id) ON DELETE CASCADE,
            PRIMARY KEY(CityId, DeviceId)
        );
        CREATE INDEX IX_CityDeviceCoverage_Device ON dbo.CityDeviceCoverage(DeviceId);
    END;
    IF OBJECT_ID(N'dbo.FK_CityCorrections_ServiceCities',N'F') IS NULL
        ALTER TABLE dbo.CityCorrections WITH CHECK ADD CONSTRAINT FK_CityCorrections_ServiceCities
            FOREIGN KEY(CityId) REFERENCES dbo.ServiceCities(Id);

    -- Dynamic DDL keeps the database guard, schema and procedure in one transaction.
    EXEC(N'CREATE OR ALTER PROCEDURE dbo.SaveCityCoverage
        @Id int, @Name nvarchar(60), @Active bit, @Devices xml
    AS
    BEGIN
        SET NOCOUNT ON;
        SET XACT_ABORT ON;
        BEGIN TRY
            BEGIN TRANSACTION;
            IF @Id = 0
            BEGIN
                INSERT dbo.ServiceCities(Name,Active) VALUES(@Name,@Active);
                SET @Id = CONVERT(int,SCOPE_IDENTITY());
            END
            ELSE
            BEGIN
                UPDATE dbo.ServiceCities SET Name=@Name, Active=@Active WHERE Id=@Id;
                IF @@ROWCOUNT = 0 THROW 50101, ''City missing'', 1;
            END;
            DELETE dbo.CityDeviceCoverage WHERE CityId=@Id;
            INSERT dbo.CityDeviceCoverage(CityId,DeviceId)
                SELECT @Id, n.value(''@id'', ''int'') FROM @Devices.nodes(''/devices/device'') AS d(n);
            COMMIT;
        END TRY
        BEGIN CATCH
            IF XACT_STATE() <> 0 ROLLBACK;
            THROW;
        END CATCH;
    END');
    COMMIT;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;

SELECT c.Id,c.Name,c.Active,COUNT(d.DeviceId) AS AssignedDevices
FROM dbo.ServiceCities c LEFT JOIN dbo.CityDeviceCoverage d ON d.CityId=c.Id
GROUP BY c.Id,c.Name,c.Active ORDER BY c.Id;
