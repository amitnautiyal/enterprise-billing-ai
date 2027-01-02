using System.Data;
using System.Text.Json;
using BillingAI.AI;
using Microsoft.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;

namespace BillingAI.Infrastructure;

public sealed record ChunkHit(string DocumentId, string Heading, double Distance, string Content)
{
    public string Key => $"{DocumentId}#{Heading}";
}

// What is already stored for one document. VectorHashes is keyed by chunk heading, for one profile
public sealed record StoredDocument(byte[] SourceHash, Dictionary<string, byte[]> VectorHashes);

public sealed class SqlRagStore(string connectionString)
{
    public async Task<Dictionary<string, StoredDocument>> GetStateAsync(int profileId, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT DocumentId, SourceHash FROM rag.Document;
            SELECT DocumentId, Heading, SourceHash FROM rag.ChunkEmbedding WHERE ProfileId = @ProfileId;
            """, connection);
        command.Parameters.Add("@ProfileId", SqlDbType.Int).Value = profileId;

        var state = new Dictionary<string, StoredDocument>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            state[reader.GetString(0)] = new StoredDocument((byte[])reader[1], new Dictionary<string, byte[]>());

        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct))
            state[reader.GetString(0)].VectorHashes[reader.GetString(1)] = (byte[])reader[2];

        return state;
    }

    // Document, permissions, references, chunks and vectors commit together, or not at all.
    // "embeddings" holds only the chunks that were re-embedded, keyed by heading
    public async Task SaveAsync(int profileId, CorpusDocument document, byte[] documentHash,
        IReadOnlyList<string> references, IReadOnlyDictionary<string, NewEmbedding> embeddings,
        CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        // Disposing without a commit rolls back
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(ct);

        async Task Run(string sql, params SqlParameter[] parameters)
        {
            await using var command = new SqlCommand(sql, connection, transaction);
            command.Parameters.AddRange(parameters);
            await command.ExecuteNonQueryAsync(ct);
        }

        await Run("""
            UPDATE rag.Document SET Title = @Title, DocumentType = @Type, SourceHash = @Hash
            WHERE DocumentId = @Id;
            IF @@ROWCOUNT = 0
                INSERT INTO rag.Document (DocumentId, Title, DocumentType, SourceHash)
                VALUES (@Id, @Title, @Type, @Hash);
            """,
            Text("@Id", document.Id), Text("@Title", document.Title), Text("@Type", document.Type),
            Hash(documentHash));

        // Permissions and references are replaced whole, so nothing old can survive
        await Run("""
            DELETE FROM rag.DocumentPrincipal WHERE DocumentId = @Id;
            INSERT INTO rag.DocumentPrincipal (DocumentId, Principal)
            SELECT @Id, value FROM OPENJSON(@Principals);

            DELETE FROM rag.DocumentReference WHERE DocumentId = @Id;
            INSERT INTO rag.DocumentReference (DocumentId, Reference)
            SELECT @Id, value FROM OPENJSON(@References);
            """,
            Text("@Id", document.Id),
            Text("@Principals", JsonSerializer.Serialize(document.Principals)),
            Text("@References", JsonSerializer.Serialize(references)));

        // Headings no longer in the file. Binary comparison, so a change of case counts as a rename
        await Run("""
            DELETE c FROM rag.Chunk AS c
            WHERE c.DocumentId = @Id
              AND NOT EXISTS (SELECT 1 FROM OPENJSON(@Headings) WITH (Heading nvarchar(max) '$') AS k
                              WHERE k.Heading = c.Heading COLLATE Latin1_General_BIN2);
            """,
            Text("@Id", document.Id),
            Text("@Headings", JsonSerializer.Serialize(document.Chunks.Select(c => c.Heading))));

        foreach (var chunk in document.Chunks)
        {
            // First drop vectors made from different text, then write the text
            await Run("""
                DELETE e FROM rag.ChunkEmbedding AS e
                JOIN rag.Chunk AS c ON c.DocumentId = e.DocumentId AND c.Heading = e.Heading
                WHERE c.DocumentId = @Id AND c.Heading = @Heading
                  AND CAST(c.Content AS varbinary(max)) <> CAST(@Content AS varbinary(max));

                UPDATE rag.Chunk SET Ordinal = @Ordinal, Content = @Content
                WHERE DocumentId = @Id AND Heading = @Heading;
                IF @@ROWCOUNT = 0
                    INSERT INTO rag.Chunk (DocumentId, Heading, Ordinal, Content)
                    VALUES (@Id, @Heading, @Ordinal, @Content);
                """,
                Text("@Id", document.Id), Text("@Heading", chunk.Heading), Text("@Content", chunk.Text),
                new SqlParameter("@Ordinal", SqlDbType.Int) { Value = chunk.Ordinal });
        }

        foreach (var (heading, embedding) in embeddings)
        {
            await Run("""
                UPDATE rag.ChunkEmbedding SET SourceHash = @Hash, Embedding = @Embedding
                WHERE ProfileId = @ProfileId AND DocumentId = @Id AND Heading = @Heading;
                IF @@ROWCOUNT = 0
                    INSERT INTO rag.ChunkEmbedding (ProfileId, DocumentId, Heading, SourceHash, Embedding)
                    VALUES (@ProfileId, @Id, @Heading, @Hash, @Embedding);
                """,
                new SqlParameter("@ProfileId", SqlDbType.Int) { Value = profileId },
                Text("@Id", document.Id), Text("@Heading", heading), Hash(embedding.SourceHash),
                new SqlParameter("@Embedding", SqlDbTypeExtensions.Vector)
                    { Value = new SqlVector<float>(embedding.Vector) });
        }

        await transaction.CommitAsync(ct);
    }

    // Exact search over chunks. No access filter yet: that is Day 3
    public async Task<List<ChunkHit>> SearchAsync(int profileId, ReadOnlyMemory<float> query, int top,
        IReadOnlyList<string>? references = null, CancellationToken ct = default)
    {
        // With references: documents about them, plus general documents that mention none.
        // Only fixed SQL text is inserted; the values travel as a parameter
        var filter = references is { Count: > 0 }
            ? """
              AND (EXISTS (SELECT 1 FROM rag.DocumentReference AS r
                           JOIN OPENJSON(@References) WITH (Reference varchar(100) '$') AS q
                             ON q.Reference = r.Reference
                           WHERE r.DocumentId = e.DocumentId)
                   OR NOT EXISTS (SELECT 1 FROM rag.DocumentReference AS r WHERE r.DocumentId = e.DocumentId))
              """
            : "";

        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand($"""
            SELECT TOP (@Top) e.DocumentId, e.Heading,
                   VECTOR_DISTANCE('cosine', e.Embedding, @Query) AS Distance,
                   c.Content
            FROM rag.ChunkEmbedding AS e
            JOIN rag.Chunk AS c ON c.DocumentId = e.DocumentId AND c.Heading = e.Heading
            WHERE e.ProfileId = @ProfileId
            {filter}
            ORDER BY Distance, e.DocumentId, c.Ordinal;
            """, connection);
        command.Parameters.Add("@Top", SqlDbType.Int).Value = top;
        command.Parameters.Add("@ProfileId", SqlDbType.Int).Value = profileId;
        command.Parameters.Add("@Query", SqlDbTypeExtensions.Vector).Value = new SqlVector<float>(query);
        if (filter.Length > 0)
            command.Parameters.Add(Text("@References", JsonSerializer.Serialize(references)));

        var hits = new List<ChunkHit>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            hits.Add(new ChunkHit(reader.GetString(0), reader.GetString(1),
                Convert.ToDouble(reader.GetValue(2)), reader.GetString(3)));

        return hits;
    }

    // Cascades remove permissions, references, chunks and vectors
    public async Task DeleteAsync(string documentId, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand("DELETE FROM rag.Document WHERE DocumentId = @Id;", connection);
        command.Parameters.Add(Text("@Id", documentId));
        await command.ExecuteNonQueryAsync(ct);
    }

    // Size -1 means "max": a value too long for its column raises an error instead of being cut short
    private static SqlParameter Text(string name, string value) =>
        new(name, SqlDbType.NVarChar, -1) { Value = value };

    private static SqlParameter Hash(byte[] value) =>
        new("@Hash", SqlDbType.Binary, 32) { Value = value };

    private async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }
}