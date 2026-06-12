-- One-off cleanup: delete stale games (matches StaleGameCleanupService defaults)
-- Moves and chat messages are removed via ON DELETE CASCADE

DELETE FROM "Games"
WHERE "Status" = 1  -- Active
  AND COALESCE("StartedAt", "CreatedAt") < NOW() - INTERVAL '2 hours';

DELETE FROM "Games"
WHERE "Status" = 0  -- Pending
  AND "CreatedAt" < NOW() - INTERVAL '1 hour';

DELETE FROM "Games"
WHERE "Status" = 3  -- Abandoned
  AND COALESCE("CompletedAt", "StartedAt", "CreatedAt") < NOW() - INTERVAL '7 days';

SELECT "Status", COUNT(*) AS count FROM "Games" GROUP BY "Status" ORDER BY "Status";
