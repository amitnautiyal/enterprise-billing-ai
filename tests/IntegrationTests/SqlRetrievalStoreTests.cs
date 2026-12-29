using BillingAI.Infrastructure;

public class SqlRetrievalStoreTests(SqlTestDatabase db) : IClassFixture<SqlTestDatabase>
{
    private async Task<string> Search(string[]? references = null, bool includeGeneral = false, int top = 10)
    {
        var hits = await db.Store.SearchAsync(
            db.ProfileId, SqlTestDatabase.Vector(1f, 0f), top, references, includeGeneral);
        return string.Join(",", hits.Select(h => h.DocumentId));
    }

    [SqlFact]
    public async Task NoFilter_ReturnsNearestFirst_WithContent()
    {
        var hits = await db.Store.SearchAsync(db.ProfileId, SqlTestDatabase.Vector(1f, 0f), 10);

        Assert.Equal("A,B,G,M", string.Join(",", hits.Select(h => h.DocumentId)));
        Assert.Equal("content of A", hits[0].Content);
        Assert.Equal(0, hits[0].Distance, 5);   // same direction, to 5 decimal places
    }

    [SqlFact]
    public async Task StrictFilter_ReturnsOnlyMatchingDocuments() =>
        Assert.Equal("A,M", await Search(["INV-1001"]));

    [SqlFact]
    public async Task WithGeneral_AddsDocumentsThatHaveNoReference() =>
        Assert.Equal("A,G,M", await Search(["INV-1001"], includeGeneral: true));

    [SqlFact]
    public async Task UnknownReference_NeverFallsBackToOtherReferences()
    {
        Assert.Equal("", await Search(["INV-9999"]));
        Assert.Equal("G", await Search(["INV-9999"], includeGeneral: true));
    }

    [SqlFact]
    public async Task SeveralReferences_ReturnEachDocumentOnce() =>
        Assert.Equal("A,B,M", await Search(["INV-1001", "INV-1002", "INV-1003"]));

    [SqlFact]
    public async Task Top_LimitsToTheNearest() =>
        Assert.Equal("A,B", await Search(top: 2));

    [SqlFact]
    public async Task KnownReferences_AreLimitedToWhatTheProfileCanReturn()
    {
        string[] asked = ["INV-1001", "INV-7777", "INV-8888", "INV-9999"];

        Assert.Equal(["INV-1001"], await db.Store.FindKnownReferencesAsync(db.ProfileId, asked));
        Assert.Equal(["INV-8888"], await db.Store.FindKnownReferencesAsync(db.OtherProfileId, asked));
    }

    [SqlFact]
    public async Task FindProfile_DoesNotCreateAMissingOne()
    {
        var missing = SqlTestDatabase.Profile with { ModelName = "never-ingested" };

        Assert.Equal(db.ProfileId, await db.Store.FindProfileIdAsync(SqlTestDatabase.Profile));
        Assert.Null(await db.Store.FindProfileIdAsync(missing));
        Assert.Null(await db.Store.FindProfileIdAsync(missing));
    }
}