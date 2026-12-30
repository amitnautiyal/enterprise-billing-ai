using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;

const int Rows = 100_000, Dimensions = 768, Clusters = 200, Queries = 100;

var configured = Environment.GetEnvironmentVariable("ConnectionStrings__BillingAI")
    ?? throw new InvalidOperationException("Set ConnectionStrings__BillingAI first.");
// Always the lab database, never BillingAI
var connectionString = new SqlConnectionStringBuilder(configured) { InitialCatalog = "BillingAI_VectorLab" }
    .ConnectionString;

// Fixed seeds, so every run produces the same data
var centreRandom = new Random(1);
var centres = Enumerable.Range(0, Clusters)
    .Select(_ => Enumerable.Range(0, Dimensions).Select(_ => Gaussian(centreRandom)).ToArray())
    .ToArray();

await using var connection = new SqlConnection(connectionString);
await connection.OpenAsync();

switch (args.FirstOrDefault())
{
    case "load": await Load(); break;
    case "exact": await Exact(); break;
    default: Console.WriteLine("Usage: load | exact"); break;
}

async Task Load()
{
    // Dropping the table also drops the probe's index
    await Execute("""
        ALTER DATABASE CURRENT SET RECOVERY SIMPLE;
        DROP TABLE IF EXISTS dbo.Item;
        CREATE TABLE dbo.Item
        (
            Id        int         NOT NULL PRIMARY KEY CLUSTERED,
            Bucket    int         NOT NULL,
            Embedding vector(768) NOT NULL
        );
        """);

    var random = new Random(2);
    var watch = Stopwatch.StartNew();
    using var bulk = new SqlBulkCopy(connection) { DestinationTableName = "dbo.Item", BulkCopyTimeout = 600 };

    var table = NewBatch();
    for (var id = 1; id <= Rows; id++)
    {
        table.Rows.Add(id, random.Next(100), new SqlVector<float>(Near(random)));
        if (id % 5000 != 0 && id != Rows) continue;

        await bulk.WriteToServerAsync(table);
        table = NewBatch();   // start a fresh table; Clear() fails on the vector column
        Console.WriteLine($"{id} rows, {watch.Elapsed.TotalSeconds:F0} s");
    }

    await Execute("CREATE INDEX IX_Item_Bucket ON dbo.Item (Bucket);");
}

// An empty in-memory table matching dbo.Item
static DataTable NewBatch()
{
    var table = new DataTable();
    table.Columns.Add("Id", typeof(int));
    table.Columns.Add("Bucket", typeof(int));
    table.Columns.Add("Embedding", typeof(SqlVector<float>));
    return table;
}

async Task Exact()
{
    var random = new Random(3);
    var queries = Enumerable.Range(0, Queries).Select(_ => Near(random)).ToArray();
    var truth = new Dictionary<string, List<int[]>>();

    // null = no filter; 10 = about 10% of rows; 1 = about 1%
    foreach (int? limit in new int?[] { null, 10, 1 })
    {
        var name = limit is null ? "all" : $"{limit}pct";
        var where = limit is null ? "" : $"WHERE Bucket < {limit}";   // our own constants, not input
        var sql = $"SELECT TOP (10) Id FROM dbo.Item {where} " +
                  "ORDER BY VECTOR_DISTANCE('cosine', Embedding, @Query), Id;";

        await Search(sql, queries[0]);   // warm-up, not timed

        var times = new List<double>();
        truth[name] = [];
        foreach (var query in queries)
        {
            var watch = Stopwatch.StartNew();
            truth[name].Add(await Search(sql, query));
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        Console.WriteLine($"exact {name,-6} p50 {times[49]:F1} ms  p95 {times[94]:F1} ms");
    }

    await File.WriteAllTextAsync("spikes/VectorLab/exact-top10.json", JsonSerializer.Serialize(truth));
}

async Task<int[]> Search(string sql, float[] query)
{
    await using var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
    command.Parameters.Add("@Query", SqlDbTypeExtensions.Vector).Value = new SqlVector<float>(query);
    var ids = new List<int>();
    await using var reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync()) ids.Add(reader.GetInt32(0));
    return ids.ToArray();
}

async Task Execute(string sql)
{
    await using var command = new SqlCommand(sql, connection) { CommandTimeout = 600 };
    await command.ExecuteNonQueryAsync();
}

// A point scattered around one randomly chosen cluster centre
float[] Near(Random random)
{
    var centre = centres[random.Next(Clusters)];
    return centre.Select(value => value + 0.6f * Gaussian(random)).ToArray();
}

// Box-Muller transform: turns two uniform numbers into a normally distributed one
static float Gaussian(Random random) =>
    (float)(Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()));