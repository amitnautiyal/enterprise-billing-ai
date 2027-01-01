SET NOCOUNT ON;
USE BillingAI;
GO

IF SCHEMA_ID(N'rag') IS NULL EXEC (N'CREATE SCHEMA rag');
GO

IF OBJECT_ID(N'rag.Document') IS NULL
CREATE TABLE rag.Document
(
    DocumentId   varchar(20)   NOT NULL CONSTRAINT PK_rag_Document PRIMARY KEY,
    Title        nvarchar(200) NOT NULL,
    DocumentType varchar(20)   NOT NULL,
    SourceHash   binary(32)    NOT NULL   -- title, type, principals and chunk text
);

-- A document with no rows here is visible to nobody
IF OBJECT_ID(N'rag.DocumentPrincipal') IS NULL
CREATE TABLE rag.DocumentPrincipal
(
    DocumentId varchar(20) NOT NULL REFERENCES rag.Document (DocumentId) ON DELETE CASCADE,
    Principal  varchar(50) NOT NULL,      -- role:support, customer:C001
    CONSTRAINT PK_rag_DocumentPrincipal PRIMARY KEY (DocumentId, Principal),
    INDEX IX_rag_DocumentPrincipal (Principal, DocumentId)
);

IF OBJECT_ID(N'rag.DocumentReference') IS NULL
CREATE TABLE rag.DocumentReference
(
    DocumentId varchar(20) NOT NULL REFERENCES rag.Document (DocumentId) ON DELETE CASCADE,
    Reference  varchar(20) NOT NULL,      -- INV-1001
    CONSTRAINT PK_rag_DocumentReference PRIMARY KEY (DocumentId, Reference),
    INDEX IX_rag_DocumentReference (Reference, DocumentId)
);

IF OBJECT_ID(N'rag.Chunk') IS NULL
CREATE TABLE rag.Chunk
(
    DocumentId varchar(20)   NOT NULL REFERENCES rag.Document (DocumentId) ON DELETE CASCADE,
    Heading    nvarchar(200) NOT NULL,
    Ordinal    int           NOT NULL,    -- position in the document
    Content    nvarchar(max) NOT NULL,
    CONSTRAINT PK_rag_Chunk PRIMARY KEY (DocumentId, Heading)
);

IF OBJECT_ID(N'rag.ChunkEmbedding') IS NULL
CREATE TABLE rag.ChunkEmbedding
(
    ProfileId  int           NOT NULL REFERENCES dbo.EmbeddingProfile (ProfileId),
    DocumentId varchar(20)   NOT NULL,
    Heading    nvarchar(200) NOT NULL,
    SourceHash binary(32)    NOT NULL,    -- exact text sent to the model
    Embedding  vector(768)   NOT NULL,
    CONSTRAINT PK_rag_ChunkEmbedding PRIMARY KEY (ProfileId, DocumentId, Heading),
    CONSTRAINT FK_rag_ChunkEmbedding_Chunk FOREIGN KEY (DocumentId, Heading)
        REFERENCES rag.Chunk (DocumentId, Heading) ON DELETE CASCADE
);
GO

-- Check: child tables and what happens when the parent row is deleted
SELECT OBJECT_NAME(parent_object_id)     AS child_table,
       OBJECT_NAME(referenced_object_id) AS parent_table,
       delete_referential_action_desc    AS on_delete
FROM sys.foreign_keys
WHERE SCHEMA_NAME(schema_id) = N'rag'
ORDER BY child_table, parent_table;
GO