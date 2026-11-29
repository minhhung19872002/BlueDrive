-- BlueSite Phase 0 / Z3: permission trimming and column storage on a 1,000,000-item list.
-- Run on a throw-away PostgreSQL 16:  psql -v ON_ERROR_STOP=1 -f z3-list-permissions.sql
-- Shape (spec section 4, Z3): 1 list, 1,000,000 items, 1 % of them (10,000) with unique permissions, a viewer in 50 groups;
-- a 100-row view with filter / sort / group on custom columns. Two storages are compared:
--   A. list_items.values jsonb + expression indexes on the indexed columns (partial per list)
--   B. typed value table list_item_values(item_id, column_key, text/number/date)
CREATE EXTENSION IF NOT EXISTS ltree;
DROP SCHEMA IF EXISTS z3 CASCADE;
CREATE SCHEMA z3;
SET search_path = z3, public;

CREATE TABLE securables (id uuid PRIMARY KEY, kind text NOT NULL, parent_id uuid, path ltree NOT NULL, acl_scope_id uuid NOT NULL, is_deleted boolean NOT NULL DEFAULT false);
CREATE TABLE scope_grants (scope_id uuid NOT NULL, principal_id uuid NOT NULL, permissions bigint NOT NULL, PRIMARY KEY (scope_id, principal_id));
CREATE INDEX ON scope_grants (principal_id, scope_id);
CREATE TABLE list_items (id uuid PRIMARY KEY, list_id uuid NOT NULL, values jsonb NOT NULL, modified_at timestamptz NOT NULL);
CREATE TABLE list_item_values (item_id uuid NOT NULL, list_id uuid NOT NULL, column_key text NOT NULL, text_value text, number_value numeric, date_value timestamptz,
                               PRIMARY KEY (item_id, column_key));

-- Principals: the viewer, 50 groups of the viewer, 200 groups the viewer is not in.
CREATE TABLE principals AS SELECT gen_random_uuid() AS id, g AS n FROM generate_series(1, 251) g;
CREATE TABLE viewer AS SELECT array_agg(id) AS ids FROM principals WHERE n <= 51; -- self + 50 groups

-- Space root, list node; the list inherits the root scope granted to group #2 (a "Members" Space group the viewer is in).
INSERT INTO securables VALUES ('00000000-0000-0000-0000-000000000001', 'space', NULL, 'root', '00000000-0000-0000-0000-000000000001');
INSERT INTO securables VALUES ('00000000-0000-0000-0000-000000000002', 'list', '00000000-0000-0000-0000-000000000001', 'root.list', '00000000-0000-0000-0000-000000000001');
INSERT INTO scope_grants SELECT '00000000-0000-0000-0000-000000000001', id, 1 FROM principals WHERE n = 2;

-- 1,000,000 items.
INSERT INTO list_items
SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000002',
       jsonb_build_object('title', 'Item ' || g, 'status', (ARRAY['New','Active','Blocked','Done','Cancelled'])[1 + g % 5],
                          'priority', g % 100, 'due', to_char(timestamptz '2026-01-01' + (g % 720) * interval '1 day', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                          'owner', 'user' || (g % 400)),
       timestamptz '2026-01-01' + g * interval '1 second'
FROM generate_series(1, 1000000) g;

INSERT INTO securables SELECT id, 'list_item', '00000000-0000-0000-0000-000000000002', ('root.list.' || replace(id::text, '-', ''))::ltree,
                              '00000000-0000-0000-0000-000000000001' FROM list_items;
-- 1 %: unique scope; half of them shared with one of the viewer's groups, half only with groups the viewer is not in.
WITH u AS (SELECT id, row_number() OVER () AS r FROM list_items ORDER BY random() LIMIT 10000)
UPDATE securables s SET acl_scope_id = s.id FROM u WHERE s.id = u.id;
INSERT INTO scope_grants
SELECT s.id, (SELECT id FROM principals WHERE n = CASE WHEN abs(hashtext(s.id::text)) % 2 = 0 THEN 3 + abs(hashtext(s.id::text)) % 48 ELSE 100 + abs(hashtext(s.id::text)) % 150 END), 1
FROM securables s WHERE s.kind = 'list_item' AND s.acl_scope_id = s.id;
CREATE INDEX ON securables (acl_scope_id);
CREATE INDEX ON securables USING gist (path);

-- Storage A: expression indexes on the indexed columns (status, due, priority), partial to the list.
CREATE INDEX li_status_due ON list_items ((values->>'status'), (values->>'due') DESC, id) WHERE list_id = '00000000-0000-0000-0000-000000000002';
CREATE INDEX li_priority ON list_items (((values->>'priority')::numeric), id) WHERE list_id = '00000000-0000-0000-0000-000000000002';
CREATE INDEX li_due ON list_items ((values->>'due') DESC, id) WHERE list_id = '00000000-0000-0000-0000-000000000002';

-- Storage B: typed value table.
INSERT INTO list_item_values SELECT id, list_id, 'status', values->>'status', NULL, NULL FROM list_items;
INSERT INTO list_item_values SELECT id, list_id, 'priority', NULL, (values->>'priority')::numeric, NULL FROM list_items;
INSERT INTO list_item_values SELECT id, list_id, 'due', NULL, NULL, (values->>'due')::timestamptz FROM list_items;
CREATE INDEX ON list_item_values (list_id, column_key, text_value, item_id);
CREATE INDEX ON list_item_values (list_id, column_key, number_value, item_id);
CREATE INDEX ON list_item_values (list_id, column_key, date_value, item_id);
ANALYZE;

-- p95 of N runs of a query (milliseconds).
CREATE FUNCTION bench(label text, q text, n int DEFAULT 30) RETURNS TABLE (query text, p50_ms numeric, p95_ms numeric, rows bigint) LANGUAGE plpgsql AS $$
DECLARE t0 timestamptz; d numeric[] := '{}'; c bigint;
BEGIN
  EXECUTE q; -- warm
  FOR i IN 1..n LOOP
    t0 := clock_timestamp();
    EXECUTE 'SELECT count(*) FROM (' || q || ') x' INTO c;
    d := d || (extract(epoch FROM clock_timestamp() - t0) * 1000)::numeric;
  END LOOP;
  RETURN QUERY SELECT label, round(percentile_cont(0.5) WITHIN GROUP (ORDER BY v)::numeric, 1), round(percentile_cont(0.95) WITHIN GROUP (ORDER BY v)::numeric, 1), c
               FROM unnest(d) v;
END $$;

-- The trimming sub-query BlueDrive uses (AccessFilter.Visible): scopes where one of the viewer's principals has ViewItems.
CREATE VIEW visible_scopes AS SELECT g.scope_id FROM scope_grants g, viewer v WHERE g.principal_id = ANY (v.ids) AND (g.permissions & 1) <> 0;

SELECT * FROM bench('A1 jsonb: status=Active, sort due desc, 100 rows, trimmed',
  $q$SELECT i.id FROM list_items i JOIN securables s ON s.id = i.id
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND i.values->>'status' = 'Active' AND NOT s.is_deleted
       AND s.acl_scope_id IN (SELECT scope_id FROM visible_scopes)
     ORDER BY i.values->>'due' DESC, i.id LIMIT 100$q$)
UNION ALL SELECT * FROM bench('A2 jsonb: priority > 90, sort priority, 100 rows, trimmed',
  $q$SELECT i.id FROM list_items i JOIN securables s ON s.id = i.id
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND (i.values->>'priority')::numeric > 90 AND NOT s.is_deleted
       AND s.acl_scope_id IN (SELECT scope_id FROM visible_scopes)
     ORDER BY (i.values->>'priority')::numeric, i.id LIMIT 100$q$)
UNION ALL SELECT * FROM bench('A3 jsonb: page 50 (offset 4900) sort due desc, trimmed',
  $q$SELECT i.id FROM list_items i JOIN securables s ON s.id = i.id
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND NOT s.is_deleted AND s.acl_scope_id IN (SELECT scope_id FROM visible_scopes)
     ORDER BY i.values->>'due' DESC, i.id LIMIT 100 OFFSET 4900$q$)
UNION ALL SELECT * FROM bench('A4 jsonb: group by status (counts), filter due in 2026-Q1, trimmed',
  $q$SELECT i.values->>'status', count(*) FROM list_items i JOIN securables s ON s.id = i.id
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND i.values->>'due' >= '2026-01-01' AND i.values->>'due' < '2026-04-01'
       AND NOT s.is_deleted AND s.acl_scope_id IN (SELECT scope_id FROM visible_scopes)
     GROUP BY 1$q$, 10)
UNION ALL SELECT * FROM bench('A5 jsonb: total visible (count), status=Blocked, trimmed',
  $q$SELECT count(*) FROM list_items i JOIN securables s ON s.id = i.id
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND i.values->>'status' = 'Blocked'
       AND NOT s.is_deleted AND s.acl_scope_id IN (SELECT scope_id FROM visible_scopes)$q$, 10)
UNION ALL SELECT * FROM bench('B1 typed: status=Active, sort due desc, 100 rows, trimmed',
  $q$SELECT i.id FROM list_items i JOIN securables s ON s.id = i.id
     JOIN list_item_values st ON st.item_id = i.id AND st.column_key = 'status'
     JOIN list_item_values du ON du.item_id = i.id AND du.column_key = 'due'
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND st.text_value = 'Active' AND NOT s.is_deleted
       AND s.acl_scope_id IN (SELECT scope_id FROM visible_scopes)
     ORDER BY du.date_value DESC, i.id LIMIT 100$q$)
UNION ALL SELECT * FROM bench('B2 typed: priority > 90, sort priority, 100 rows, trimmed',
  $q$SELECT i.id FROM list_items i JOIN securables s ON s.id = i.id
     JOIN list_item_values pr ON pr.item_id = i.id AND pr.column_key = 'priority'
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND pr.number_value > 90 AND NOT s.is_deleted
       AND s.acl_scope_id IN (SELECT scope_id FROM visible_scopes)
     ORDER BY pr.number_value, i.id LIMIT 100$q$);

SELECT pg_size_pretty(pg_total_relation_size('z3.list_items')) AS list_items_size, pg_size_pretty(pg_total_relation_size('z3.list_item_values')) AS typed_values_size;

-- Deep pages: keyset ("after" = last row of the previous page) instead of OFFSET.
CREATE TABLE z3.cursor AS SELECT i.values->>'due' AS due, i.id FROM z3.list_items i JOIN z3.securables s ON s.id = i.id
  WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND NOT s.is_deleted AND s.acl_scope_id IN (SELECT scope_id FROM z3.visible_scopes)
  ORDER BY i.values->>'due' DESC, i.id LIMIT 1 OFFSET 4899;
SELECT * FROM z3.bench('A3k jsonb: page 50 by keyset, sort due desc, trimmed',
  $q$SELECT i.id FROM z3.list_items i JOIN z3.securables s ON s.id = i.id, z3.cursor c
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND NOT s.is_deleted AND s.acl_scope_id IN (SELECT scope_id FROM z3.visible_scopes)
       AND (i.values->>'due' < c.due OR (i.values->>'due' = c.due AND i.id > c.id))
     ORDER BY i.values->>'due' DESC, i.id LIMIT 100$q$)
UNION ALL SELECT * FROM z3.bench('A6 jsonb: 100 rows default view (modified desc), trimmed',
  $q$SELECT i.id FROM z3.list_items i JOIN z3.securables s ON s.id = i.id
     WHERE i.list_id = '00000000-0000-0000-0000-000000000002' AND NOT s.is_deleted AND s.acl_scope_id IN (SELECT scope_id FROM z3.visible_scopes)
     ORDER BY i.values->>'due' DESC, i.id LIMIT 100$q$);
