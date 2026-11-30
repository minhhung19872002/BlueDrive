-- BlueSite Phase 3 acceptance (spec 8, decision Z3): 1,000,000 items in a real list of a migrated BlueDrive database.
-- The list and its columns are created through the API first (lists-1m-bench.py does it); this script adds the items as the item store
-- would (every row of the list's tenant, step B7): one securables node per item under the list, values in jsonb, item numbers, 1 % of the items with their own ACL granted to a
-- group the viewer is not in (they must not show up).
--   psql -v list_id=<uuid> -v n=1000000 -f lists-1m-seed.sql
\set ON_ERROR_STOP on
\if :{?n}
\else
  \set n 1000000
\endif

BEGIN;
CREATE TEMP TABLE l AS
SELECT s.id, s.path, s.acl_scope_id, s.space_id, s.library_id, li.tenant_id, li.last_item_number AS start
FROM securables s JOIN lists.lists li ON li.id = s.id WHERE s.id = :'list_id';

CREATE TEMP TABLE seed AS
SELECT gen_random_uuid() AS id, (SELECT start FROM l) + g AS number, g FROM generate_series(1, :n) g;

INSERT INTO lists.list_items (id, list_id, number, values, version_major, version_minor, approval_status, created_at, created_by, tenant_id)
SELECT s.id, l.id, s.number,
       jsonb_build_object(
         'title', 'Item ' || s.g,
         'status', (ARRAY['New', 'Active', 'Blocked', 'Done'])[1 + s.g % 4],
         'priority', s.g % 100,
         'due', to_char(timestamp '2026-01-01' + (s.g % 720) * interval '1 day', 'YYYY-MM-DD"T"HH24:MI:SS.US0"Z"')),
       1, 0, 'approved', now() - (s.g || ' seconds')::interval, NULL, l.tenant_id
FROM seed s, l;

INSERT INTO securables (id, tenant_id, kind, parent_id, library_id, space_id, path, name, has_unique_acl, acl_scope_id, is_deleted)
SELECT s.id, l.tenant_id, 'list_item', l.id, l.library_id, l.space_id, (l.path::text || '.' || replace(s.id::text, '-', ''))::ltree, 'Item ' || s.g, false, l.acl_scope_id, false
FROM seed s, l;

-- 1 %: own ACL for a principal nobody in the test is a member of.
CREATE TEMP TABLE stranger AS SELECT gen_random_uuid() AS id;
INSERT INTO principals (id, tenant_id, kind, display_name) SELECT stranger.id, l.tenant_id, 'group', 'Z3 stranger group' FROM stranger, l;
UPDATE securables s SET has_unique_acl = true, acl_scope_id = s.id FROM seed WHERE s.id = seed.id AND seed.g % 100 = 0;
INSERT INTO acl_scopes (scope_id, tenant_id, acl_version) SELECT seed.id, l.tenant_id, 1 FROM seed, l WHERE seed.g % 100 = 0;
INSERT INTO scope_grants (scope_id, tenant_id, principal_id, permissions) SELECT seed.id, l.tenant_id, stranger.id, 1 FROM seed, stranger, l WHERE seed.g % 100 = 0;

UPDATE lists.lists SET last_item_number = (SELECT start FROM l) + :n,
       item_count = (SELECT count(*) FROM lists.list_items WHERE list_id = :'list_id' AND deleted_at IS NULL) WHERE id = :'list_id';
COMMIT;
ANALYZE lists.list_items;
ANALYZE securables;
ANALYZE scope_grants;
