# Catalogue & Excel import (NV-TD-04 / Master Plan 6.2)

## API

- GET /api/jobs/catalogue: guest/public choices, only active names and IDs.
- GET /api/recruiting/catalogue: existing Recruiter/Admin choices, same cache key.
- Admin only GET /api/admin/catalogue/skills or /categories: all rows including retired.
- POST /api/admin/catalogue/{skills|categories} with {"name":"C#"}; 201 on creation.
- PUT /api/admin/catalogue/{kind}/{id} with {"name":"C# new"}; does not change active state.
- POST /api/admin/catalogue/{kind}/{id}/retire: flag inactive, preserves existing job links.
- GET /api/admin/catalogue/skills/template: download one-column .xlsx with Name header.
- POST /api/admin/catalogue/skills/import?preview=true (default), multipart form "file": row validation only, no SQL writes except temporary session table; re-upload with preview=false to commit valid rows in one transaction. Response {"preview":true,"rows":[{"row":2,"name":"C#","status":"ready","message":"..."}]}. Status values: ready, created, duplicate_file, duplicate_existing, invalid. Invalid rows are skipped; valid rows saved together. Previously retired names are duplicates, never implicitly reactivated. SQL collation follows database default (schema is Vietnamese_CI_AS); accents/punctuation retained. Both mutations and imports write audit history transactionally.
- Limits: .xlsx only, maximum 5 MiB uploaded, 24 MiB expanded ZIP, exactly one sheet/one Name column, rows 2–501, 100 text characters per name. Formula, blank, numeric cells rejected by row; malformed workbook rejected as a whole.

## Redis

Compose already supplies ConnectionStrings__Redis=redis:6379. With the connection unspecified, native Windows remains SQL-only. When configured, the active catalogue uses Microsoft.Extensions.Caching.StackExchangeRedis through IDistributedCache, with 2-minute absolute TTL, logs hit/miss and post-commit invalidation. Cache unavailable (read/fill/remove) does not stop SQL; failed invalidation bypasses the cache for the process until TTL expires. Each key includes a hash of SQL server/database plus optional Catalogue__CacheScope; no private data or credentials cached. No Redis flush. Current single API instance is protected from an in-process stale-fill race; cross-process failed invalidation may leave stale values until the bounded TTL. Job save validates active selections against SQL, not the cache; previously linked inactive skills remain editable only when preserved as existing links. Future public ranking/report caches have separate concerns.

## Test plan

- Ordinary dotnet test with no JOBPORTAL_TEST_SQL or JOBPORTAL_TEST_REDIS executes fake cache and workbook tests, public API/Swagger auth check. It does not verify SQL or Redis.
- To run SQL test, an explicitly isolated localhost\\SQLEXPRESS JobPortalDb_DotTest_* database must be ready. Set JOBPORTAL_TEST_SQL to its connection string privately; filter FullyQualifiedName~CatalogueSqlTests. Test preflights DB name, instance and effective API configuration before any writes. It uses fictional fixtures, one category and skills, preview/save/duplicates/retirement, owner draft/edit retaining retired required skill, new selection rejected, and cache invalidation against an in-memory IDistributedCache.
- For actual Redis, use a separate disposable loopback Redis service (e.g. temporary port 6389; no production traffic), set JOBPORTAL_TEST_REDIS=127.0.0.1:6389 and filter FullyQualifiedName~CatalogueRedisTests. It checks key creation, bounded TTL, hit, post-commit removal, refill and unrelated key unchanged. It deletes only its own two randomly named test keys. No need to expose Compose Redis in daily operation.

Do not claim 6.2 verified against real SQL/Redis until the corresponding guarded tests have actually passed.

