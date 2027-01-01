using System.Text.RegularExpressions;
using BillingAI.AI;
using BillingAI.Infrastructure;
using Microsoft.Data.SqlClient;

// A [Fact] that is skipped, visibly, when no SQL Server is configured
public sealed class SqlFactAttribute : FactAttribute
{
    public const string Variable = "ConnectionStrings__BillingAI";

    public SqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to run the SQL store tests.";
    }
}

// One throwaway database per test class, seeded once. The tests only read it
public sealed class SqlTestDatabase : IAsyncLifetime
{
    private readonly string _name = $"BillingAI_Test_{Guid.NewGuid():N}";
    private string? _server;

    public SqlRetrievalStore Store { get; private set; } = null!;
    public string ConnectionString { get; private set; } = "";

    public int ProfileId { get; private set; }
    public int OtherProfileId { get; private set; }

    public static EmbeddingProfile Profile { get; } = new("test-model", 768, "{0}", "{0}");

    // 768 dimensions with only the first two used, so distances are easy to reason about
    public static float[] Vector(float x, float y)
    {
        var v = new float[768];
        v[0] = x;
        v[1] = y;
        return v;
    }

    public async Task InitializeAsync()
    {
        var configured = Environment.GetEnvironmentVariable(SqlFactAttribute.Variable);
        if (string.IsNullOrWhiteSpace(configured)) return;

        _server = new SqlConnectionStringBuilder(configured) { InitialCatalog = "master", Pooling = false }
            .ConnectionString;

        var script = string.Join("\nGO\n",
        await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "001-retrieval-schema.sql")),
        await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "003-rag-schema.sql")));
        await using (var connection = new SqlConnection(_server))
        {
            await connection.OpenAsync();
            // GO is a sqlcmd separator, not T-SQL, so run the batches one at a time
            foreach (var batch in Regex.Split(script.Replace("BillingAI", _name), @"^\s*GO\s*$", RegexOptions.Multiline))
            {
                if (string.IsNullOrWhiteSpace(batch)) continue;
                await using var command = new SqlCommand(batch, connection);
                await command.ExecuteNonQueryAsync();
            }
        }

        ConnectionString = new SqlConnectionStringBuilder(configured) { InitialCatalog = _name }.ConnectionString;
        Store = new SqlRetrievalStore(ConnectionString);
        ProfileId = await Store.GetOrCreateProfileAsync(Profile);
        OtherProfileId = await Store.GetOrCreateProfileAsync(Profile with { ModelName = "other-model" });

        await Save(ProfileId, "A", ["INV-1001"], Vector(1f, 0f));
        await Save(ProfileId, "B", ["INV-1002"], Vector(0.9f, 0.1f));
        await Save(ProfileId, "G", [], Vector(0.5f, 0.5f));                        // general document
        await Save(ProfileId, "M", ["INV-1001", "INV-1003"], Vector(0.1f, 0.9f));
        await Save(ProfileId, "NOVECTOR", ["INV-7777"], null);                     // never embedded
        await Save(OtherProfileId, "OTHER", ["INV-8888"], Vector(1f, 0f));         // another model only
    }

    private Task Save(int profileId, string id, string[] references, float[]? vector) =>
        Store.SaveDocumentAsync(profileId, id, $"content of {id}", references,
            vector is null ? null : new NewEmbedding(new byte[32], vector));

    public async Task DisposeAsync()
    {
        if (_server is null) return;

        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(_server);
        await connection.OpenAsync();
        // _name is generated above, never input, so it is safe to place in the statement
        await using var command = new SqlCommand($"""
            IF DB_ID(N'{_name}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{_name}];
            END
            """, connection);
        await command.ExecuteNonQueryAsync();
    }
}