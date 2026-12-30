SET NOCOUNT ON;
-- Throwaway database, so preview settings never touch BillingAI
IF DB_ID(N'BillingAI_VectorLab') IS NOT NULL DROP DATABASE BillingAI_VectorLab;
CREATE DATABASE BillingAI_VectorLab;
GO
USE BillingAI_VectorLab;
GO
ALTER DATABASE SCOPED CONFIGURATION SET PREVIEW_FEATURES = ON;
GO
-- An int clustered primary key is required by the earlier index format
CREATE TABLE dbo.Item
(
    Id        int       NOT NULL PRIMARY KEY CLUSTERED,
    Tenant    int       NOT NULL,
    Embedding vector(3) NOT NULL
);
INSERT INTO dbo.Item (Id, Tenant, Embedding)
SELECT value, value % 10,
       CAST(JSON_ARRAY(RAND(CHECKSUM(NEWID())), RAND(CHECKSUM(NEWID())), RAND(CHECKSUM(NEWID()))) AS vector(3))
FROM GENERATE_SERIES(1, 200);
GO
CREATE VECTOR INDEX IX_Item_Embedding ON dbo.Item (Embedding)
WITH (METRIC = 'cosine', TYPE = 'DiskANN');
GO
SELECT @@VERSION AS build;
SELECT i.name, JSON_VALUE(v.build_parameters, '$.Version') AS index_version
FROM sys.vector_indexes AS v
JOIN sys.indexes AS i ON i.object_id = v.object_id AND i.index_id = v.index_id;
GO
-- Can the indexed table still be written to? EXEC lets CATCH see the error
BEGIN TRY
    EXEC(N'INSERT INTO dbo.Item VALUES (1001, 1, CAST(''[1,0,0]'' AS vector(3)));');
    SELECT 'insert succeeded' AS write_test;
END TRY
BEGIN CATCH
    SELECT ERROR_NUMBER() AS error_number, ERROR_MESSAGE() AS write_test;
END CATCH;