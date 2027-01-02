using BillingAI.AI;
using BillingAI.Infrastructure;
using Microsoft.Data.SqlClient;

public class SqlRagStoreTests(SqlTestDatabase db) : IClassFixture<SqlTestDatabase>
{
    // Each test uses its own document ID, because the class shares one database
    private static CorpusDocument Doc(string id, string[] principals, params (string Heading, string Text)[] sections) =>
        new(id, "Title", "faq", principals,
            sections.Select((s, i) => new DocumentChunk(id, i, s.Heading, s.Text)).ToList());

    private SqlRagStore Store => new(db.ConnectionString);

    private Task Save(CorpusDocument document, params string[] embed) =>
        Store.SaveAsync(db.ProfileId, document, new byte[32], [], Vectors(embed));

    private static Dictionary<string, NewEmbedding> Vectors(string[] headings) =>
        headings.ToDictionary(h => h, _ => new NewEmbedding(new byte[32], SqlTestDatabase.Vector(1f, 0f)));

    // Runs a one-column query for a document and joins the values
    private async Task<string> Query(string sql, string id)
    {
        await using var connection = new SqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);

        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            values.Add(reader.GetValue(0).ToString()!);
        return string.Join(",", values);
    }

    private Task<string> Principals(string id) =>
        Query("SELECT Principal FROM rag.DocumentPrincipal WHERE DocumentId = @Id ORDER BY Principal;", id);

    private Task<string> Headings(string id) =>
        Query("SELECT Heading FROM rag.Chunk WHERE DocumentId = @Id ORDER BY Ordinal;", id);

    private Task<string> VectorCount(string id) =>
        Query("SELECT COUNT(*) FROM rag.ChunkEmbedding WHERE DocumentId = @Id;", id);

    [SqlFact]
    public async Task Save_StoresPermissionsChunksAndVectors()
    {
        await Save(Doc("SAVE", ["role:support", "customer:C001"], ("A", "a"), ("B", "b")), "A", "B");

        Assert.Equal("customer:C001,role:support", await Principals("SAVE"));
        Assert.Equal("A,B", await Headings("SAVE"));
        var state = await Store.GetStateAsync(db.ProfileId);
        Assert.Equal(["A", "B"], state["SAVE"].VectorHashes.Keys.Order());
    }

    [SqlFact]
    public async Task AccessOnlyChange_ReplacesPermissions_AndKeepsVectors()
    {
        await Save(Doc("ACCESS", ["role:support", "role:customer"], ("A", "a")), "A");
        await Save(Doc("ACCESS", ["role:support"], ("A", "a")));

        Assert.Equal("role:support", await Principals("ACCESS"));
        Assert.Equal("1", await VectorCount("ACCESS"));
    }

    [SqlFact]
    public async Task ChangedText_DropsOldVectorsForEveryProfile()
    {
        var before = Doc("TEXT", ["role:support"], ("A", "old"));
        await Save(before, "A");
        await Store.SaveAsync(db.OtherProfileId, before, new byte[32], [], Vectors(["A"]));

        await Save(Doc("TEXT", ["role:support"], ("A", "new")));

        Assert.Equal("0", await VectorCount("TEXT"));
    }

    [SqlFact]
    public async Task RemovedOrRenamedHeading_IsDeletedWithItsVector()
    {
        await Save(Doc("HEAD", ["role:support"], ("Keep", "k"), ("Gone", "g"), ("case", "c")), "Keep", "Gone", "case");
        await Save(Doc("HEAD", ["role:support"], ("Keep", "k"), ("Case", "c")));

        Assert.Equal("Keep,Case", await Headings("HEAD"));
        Assert.Equal("1", await VectorCount("HEAD"));
    }

    [SqlFact]
    public async Task Delete_RemovesEverythingForTheDocument()
    {
        await Save(Doc("DEL", ["role:support"], ("A", "a")), "A");

        await Store.DeleteAsync("DEL");

        Assert.Equal("", await Principals("DEL"));
        Assert.Equal("", await Headings("DEL"));
        Assert.Equal("0", await VectorCount("DEL"));
    }

    [SqlFact]
    public async Task FailedSave_LeavesThePreviousVersion()
    {
        await Save(Doc("ATOM", ["role:support"], ("A", "old")), "A");

        // A 3-dimension vector is rejected by the last statement in the transaction
        var bad = new Dictionary<string, NewEmbedding> { ["A"] = new(new byte[32], new float[] { 1, 0, 0 }) };
        await Assert.ThrowsAsync<SqlException>(() => Store.SaveAsync(
            db.ProfileId, Doc("ATOM", ["role:customer"], ("A", "new")), new byte[32], [], bad));

        Assert.Equal("role:support", await Principals("ATOM"));
        Assert.Equal("old", await Query("SELECT Content FROM rag.Chunk WHERE DocumentId = @Id;", "ATOM"));
        Assert.Equal("1", await VectorCount("ATOM"));
    }

    [SqlFact]
    public async Task Search_ReferenceFilter_KeepsGeneralAndDropsOtherInvoices()
    {
        async Task Add(string id, params string[] references) => await Store.SaveAsync(
            db.ProfileId, Doc(id, ["role:support"], ("A", id)), new byte[32], references, Vectors(["A"]));

        await Add("MINE", "INV-8001");
        await Add("THEIRS", "INV-8002");
        await Add("GENERAL");

        var hits = await Store.SearchAsync(db.ProfileId, SqlTestDatabase.Vector(1f, 0f), 100, ["INV-8001"]);
        var ids = hits.Select(h => h.DocumentId).ToList();

        Assert.Contains("MINE", ids);
        Assert.Contains("GENERAL", ids);
        Assert.DoesNotContain("THEIRS", ids);
    }
}