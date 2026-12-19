-- Optional SSMS smoke test after 03-city-coverage.sql. Run in a new query.
-- No permanent rows. Identity counters can advance even after rollback.
IF @@TRANCOUNT <> 0 THROW 50110, 'Use a fresh session.', 1;
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @name nvarchar(60) = N'آزمون ' + CONVERT(nvarchar(36),NEWID());
    INSERT dbo.ServiceDevices(Name, Active) VALUES (@name,1);
    DECLARE @device int = CONVERT(int,SCOPE_IDENTITY());
    DECLARE @xml xml = (SELECT @device AS [@id] FOR XML PATH('device'),ROOT('devices'),TYPE);
    EXEC dbo.SaveCityCoverage 0, @name, 1, @xml;
    DECLARE @city int = (SELECT Id FROM dbo.ServiceCities WHERE Name=@name);
    IF NOT EXISTS (SELECT 1 FROM dbo.CityDeviceCoverage WHERE CityId=@city AND DeviceId=@device)
        THROW 50111, 'Assignment failed.', 1;
    EXEC dbo.SaveCityCoverage @city, @name, 0, N'<devices/>';
    IF EXISTS (SELECT 1 FROM dbo.CityDeviceCoverage WHERE CityId=@city)
        OR NOT EXISTS (SELECT 1 FROM dbo.ServiceCities WHERE Id=@city AND Active=0)
        THROW 50112, 'Editing failed.', 1;
    EXEC dbo.SaveCityCoverage @city, @name, 1, @xml;
    DELETE dbo.ServiceCities WHERE Id=@city;
    IF EXISTS (SELECT 1 FROM dbo.CityDeviceCoverage WHERE CityId=@city)
        OR NOT EXISTS (SELECT 1 FROM dbo.ServiceDevices WHERE Id=@device)
        THROW 50113, 'Deletion failed.', 1;
    ROLLBACK;
    PRINT 'City coverage OK. Test changes rolled back.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;
