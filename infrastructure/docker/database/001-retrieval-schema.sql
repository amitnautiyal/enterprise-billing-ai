SET NOCOUNT ON;
IF DB_ID(N'BillingAI') IS NULL CREATE DATABASE BillingAI;
GO
USE BillingAI;
GO

IF OBJECT_ID(N'dbo.Document') IS NULL
CREATE TABLE dbo.Document
(
    DocumentId varchar(20)   NOT NULL CONSTRAINT PK_Document PRIMARY KEY,
    Content    nvarchar(max) NOT NULL
);

IF OBJECT_ID(N'dbo.DocumentReference') IS NULL
CREATE TABLE dbo.DocumentReference
(
    DocumentId varchar(20) NOT NULL REFERENCES dbo.Document (DocumentId),
    Reference  varchar(20) NOT NULL,   -- stored upper case, e.g. INV-1001
    CONSTRAINT PK_DocumentReference PRIMARY KEY (DocumentId, Reference),
    INDEX IX_DocumentReference_Reference (Reference, DocumentId)
);

IF OBJECT_ID(N'dbo.EmbeddingProfile') IS NULL
CREATE TABLE dbo.EmbeddingProfile
(
    ProfileId        int IDENTITY  NOT NULL CONSTRAINT PK_EmbeddingProfile PRIMARY KEY,
    ModelName        nvarchar(100) NOT NULL,
    Dimensions       int           NOT NULL,
    DocumentTemplate nvarchar(200) NOT NULL,   -- {0} marks where the text goes
    QueryTemplate    nvarchar(200) NOT NULL,
    CONSTRAINT UQ_EmbeddingProfile UNIQUE (ModelName, DocumentTemplate, QueryTemplate)
);

IF OBJECT_ID(N'dbo.DocumentEmbedding') IS NULL
CREATE TABLE dbo.DocumentEmbedding
(
    ProfileId  int         NOT NULL REFERENCES dbo.EmbeddingProfile (ProfileId),
    DocumentId varchar(20) NOT NULL REFERENCES dbo.Document (DocumentId),
    SourceHash binary(32)  NOT NULL,   -- SHA-256 of the exact text that was embedded
    Embedding  vector(768) NOT NULL,
    CONSTRAINT PK_DocumentEmbedding PRIMARY KEY (ProfileId, DocumentId)
);
GO

-- Show what exists, so a run can be checked
SELECT t.name AS table_name, c.name AS column_name,
       TYPE_NAME(c.user_type_id) AS type_name, c.max_length
FROM sys.tables AS t
JOIN sys.columns AS c ON c.object_id = t.object_id
ORDER BY t.name, c.column_id;
GO