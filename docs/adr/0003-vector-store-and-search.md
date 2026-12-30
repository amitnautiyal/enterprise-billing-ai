# ADR 0003: Vector store and search strategy

- **Status:** Accepted
- **Date:** 2026-12-30
- **Scope:** Learning-programme portfolio work, not employer production experience

## Context
The billing assistant retrieves policy and case text. Retrieval must filter by reference (and later by user access), and documents change. Live invoice and payment data comes from billing APIs, not from this store.

## Options
| Option | For | Against |
|---|---|---|
| A. SQL Server 2025, exact search | Full recall; one store; filters and writes in SQL; already tested | Cost grows with candidate rows |
| B. SQL Server 2025 DiskANN index | Approximate search for large candidate sets | Preview; on CU11 the indexed table rejected writes (error 42231) |
| C. Azure AI Search | HNSW or exhaustive KNN, filters, hybrid search, semantic ranking | Extra service, cost, sync pipeline and access filtering to secure |

## Decision
Option A.

## Evidence
100,000 synthetic 768-dimension vectors in 200 clusters; SQL Server 2025 CU11-GDR, 3 GB memory limit, one laptop; 100 sequential warm queries returning the top 10 IDs.

| Filter | p50 | p95 |
|---|---|---|
| None | 87.9 ms | 131.4 ms |
| About 10% | 25.6 ms | 43.1 ms |
| About 1% | 7.5 ms | 16.5 ms |

Index probe (200 rows): no version in `build_parameters`, and an insert failed with error 42231. Index recall and latency were not measured.

**Limits:** not measured: concurrency, cold cache, document text, the reference filter with general documents, query plans, or more than 100,000 rows.

## When to revisit
- **Re-measure:** candidates after filtering approach 50,000, or vector query p95 exceeds 200 ms.
- **Use a SQL index:** only when exact search misses that budget, the index format supports writes and filtering during search, it is GA for our platform, and measured recall@10 is at least 0.95.
- **Move to Azure AI Search:** when retrieval needs hybrid search or semantic ranking that measurably improves quality, or search must scale separately from the database. Week 5 evaluates this.
- **Why these numbers**: 200 ms leaves headroom over the measured 131 ms p95 and is small beside model response time. Recall@10 of 0.95 allows one missed exact neighbour in twenty on average. Both are starting budgets, to be checked against answer quality once RAG exists.

## Consequences
- Keep vectors behind `IRetrievalStore`, so another store can replace the query side.
- Ingestion needs its own write path for any new store.
- General documents stay in every filtered candidate set, so their growth counts towards the threshold.
- At about 3 KB per vector, 1 million vectors need about 3 GB before overhead (arithmetic, not measured). That would not fit this container's memory.

## References
- https://learn.microsoft.com/en-us/sql/t-sql/statements/create-vector-index-transact-sql
- https://learn.microsoft.com/sql/relational-databases/vectors/vectors-sql-server
- https://learn.microsoft.com/en-us/azure/search/vector-search-ranking