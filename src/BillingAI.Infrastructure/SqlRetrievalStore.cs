using System.Data;
using BillingAI.AI;
using Microsoft.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;
using System.Text.Json;

namespace BillingAI.Infrastructure;

public sealed record NewEmbedding(byte[] SourceHash, ReadOnlyMemory<float> Vector);
public sealed record SearchHit(string DocumentId, double Distance, string Content);

public sealed class SqlRetrievalStore(string connectionString) : IRetrievalStore
{
    public async Task<int> GetOrCreateProfileAsync(EmbeddingProfile profile, CancellationToken ct = default)
    {
        const string sql = """
            IF NOT EXISTS (SELECT 1 FROM dbo.EmbeddingProfile
                           WHERE ModelName = @Model AND DocumentTemplate = @Doc AND QueryTemplate = @Query)
                INSERT INTO dbo.EmbeddingProfile (ModelName, Dimensions, DocumentTemplate, QueryTemplate)
                VALUES (@Model, @Dimensions, @Doc, @Query);

            SELECT ProfileId FROM dbo.EmbeddingProfile
            WHERE ModelName = @Model AND DocumentTemplate = @Doc AND QueryTemplate = @Query;
            """;

        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@Model", SqlDbType.NVarChar, 100).Value = profile.ModelName;
        command.Parameters.Add("@Dimensions", SqlDbType.Int).Value = profile.Dimensions;
        command.Parameters.Add("@Doc", SqlDbType.NVarChar, 200).Value = profile.DocumentTemplate;
        command.Parameters.Add("@Query", SqlDbType.NVarChar, 200).Value = profile.QueryTemplate;

        return (int)(await command.ExecuteScalarAsync(ct))!;
    }

    // Null means nothing has been ingested for this model and these prefixes
    public async Task<int?> FindProfileIdAsync(EmbeddingProfile profile, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT ProfileId FROM dbo.EmbeddingProfile
            WHERE ModelName = @Model AND DocumentTemplate = @Doc AND QueryTemplate = @Query;
            """, connection);
        command.Parameters.Add("@Model", SqlDbType.NVarChar, 100).Value = profile.ModelName;
        command.Parameters.Add("@Doc", SqlDbType.NVarChar, 200).Value = profile.DocumentTemplate;
        command.Parameters.Add("@Query", SqlDbType.NVarChar, 200).Value = profile.QueryTemplate;

        return await command.ExecuteScalarAsync(ct) as int?;
    }

    // Document ID -> hash of the text behind its stored vector, for one profile
    public async Task<Dictionary<string, byte[]>> GetSourceHashesAsync(int profileId, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand(
            "SELECT DocumentId, SourceHash FROM dbo.DocumentEmbedding WHERE ProfileId = @ProfileId;", connection);
        command.Parameters.Add("@ProfileId", SqlDbType.Int).Value = profileId;

        var hashes = new Dictionary<string, byte[]>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            hashes[reader.GetString(0)] = (byte[])reader[1];

        return hashes;
    }

    public async Task<List<string>> GetDocumentIdsAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand("SELECT DocumentId FROM dbo.Document;", connection);

        var ids = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            ids.Add(reader.GetString(0));

        return ids;
    }

    // Text, references and vector commit together, or not at all. A null embedding means "unchanged"
    public async Task SaveDocumentAsync(int profileId, string documentId, string content,
        IReadOnlyList<string> references, NewEmbedding? embedding, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        // Disposing without a commit rolls back
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(ct);

        await using (var command = new SqlCommand("""
            UPDATE dbo.Document SET Content = @Content WHERE DocumentId = @Id;
            IF @@ROWCOUNT = 0 INSERT INTO dbo.Document (DocumentId, Content) VALUES (@Id, @Content);
            DELETE FROM dbo.DocumentReference WHERE DocumentId = @Id;
            """, connection, transaction))
        {
            command.Parameters.Add("@Id", SqlDbType.VarChar, 20).Value = documentId;
            command.Parameters.Add("@Content", SqlDbType.NVarChar, -1).Value = content;
            await command.ExecuteNonQueryAsync(ct);
        }

        foreach (var reference in references)
        {
            await using var command = new SqlCommand(
                "INSERT INTO dbo.DocumentReference (DocumentId, Reference) VALUES (@Id, @Reference);",
                connection, transaction);
            command.Parameters.Add("@Id", SqlDbType.VarChar, 20).Value = documentId;
            command.Parameters.Add("@Reference", SqlDbType.VarChar, 20).Value = reference;
            await command.ExecuteNonQueryAsync(ct);
        }

        if (embedding is not null)
        {
            await using var command = new SqlCommand("""
                UPDATE dbo.DocumentEmbedding SET SourceHash = @Hash, Embedding = @Embedding
                WHERE ProfileId = @ProfileId AND DocumentId = @Id;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.DocumentEmbedding (ProfileId, DocumentId, SourceHash, Embedding)
                    VALUES (@ProfileId, @Id, @Hash, @Embedding);
                """, connection, transaction);
            command.Parameters.Add("@ProfileId", SqlDbType.Int).Value = profileId;
            command.Parameters.Add("@Id", SqlDbType.VarChar, 20).Value = documentId;
            command.Parameters.Add("@Hash", SqlDbType.Binary, 32).Value = embedding.SourceHash;
            command.Parameters.Add("@Embedding", SqlDbTypeExtensions.Vector).Value =
                new SqlVector<float>(embedding.Vector);
            await command.ExecuteNonQueryAsync(ct);
        }

        await transaction.CommitAsync(ct);
    }

   // Exact search, optionally restricted by the references found in the query
    public async Task<List<SearchHit>> SearchAsync(int profileId, ReadOnlyMemory<float> query, int top,
        IReadOnlyList<string>? references = null, bool includeGeneral = false, CancellationToken ct = default)
    {
        var filter = "";
        if (references is { Count: > 0 })
        {
            // Only fixed SQL text is inserted here; the values travel as a parameter
            var general = includeGeneral
                ? "OR NOT EXISTS (SELECT 1 FROM dbo.DocumentReference AS r WHERE r.DocumentId = e.DocumentId)"
                : "";

            filter = $$"""
                AND (EXISTS (SELECT 1 FROM dbo.DocumentReference AS r
                            JOIN OPENJSON(@References) WITH (Reference varchar(100) '$') AS q
                            ON q.Reference = r.Reference
                            WHERE r.DocumentId = e.DocumentId)
                    {{general}})
                """;
        }

        var sql = $"""
            SELECT TOP (@Top) e.DocumentId,
                   VECTOR_DISTANCE('cosine', e.Embedding, @Query) AS Distance,
                   d.Content
            FROM dbo.DocumentEmbedding AS e
            JOIN dbo.Document AS d ON d.DocumentId = e.DocumentId
            WHERE e.ProfileId = @ProfileId
            {filter}
            ORDER BY Distance, e.DocumentId;
            """;

        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@Top", SqlDbType.Int).Value = top;
        command.Parameters.Add("@ProfileId", SqlDbType.Int).Value = profileId;
        command.Parameters.Add("@Query", SqlDbTypeExtensions.Vector).Value = new SqlVector<float>(query);
        if (filter.Length > 0)
            command.Parameters.Add("@References", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(references);

        var hits = new List<SearchHit>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            hits.Add(new SearchHit(reader.GetString(0), Convert.ToDouble(reader.GetValue(1)), reader.GetString(2)));
        return hits;
    }

    // Which of these references appear in a document that this profile can actually return?
    public async Task<List<string>> FindKnownReferencesAsync(int profileId, IReadOnlyList<string> references,
        CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT DISTINCT r.Reference
            FROM dbo.DocumentReference AS r
            WHERE r.Reference IN (SELECT Reference FROM OPENJSON(@References) WITH (Reference varchar(100) '$'))
              AND EXISTS (SELECT 1 FROM dbo.DocumentEmbedding AS e
                          WHERE e.ProfileId = @ProfileId AND e.DocumentId = r.DocumentId);
            """, connection);
        command.Parameters.Add("@ProfileId", SqlDbType.Int).Value = profileId;
        command.Parameters.Add("@References", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(references);

        var known = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            known.Add(reader.GetString(0));

        return known;
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }
}