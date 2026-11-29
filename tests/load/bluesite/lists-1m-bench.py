"""BlueSite Phase 3 acceptance: a 100-row view of a 1,000,000-item list, filtered/sorted on indexed columns, p95 < 400 ms (spec 8).

Usage (stdlib only):
  BASE_URL=http://localhost:5299 BD_USERNAME=admin BD_PASSWORD=... python lists-1m-bench.py setup     # creates a site + list, prints LIST_ID
  psql ... -v list_id=$LIST_ID -f lists-1m-seed.sql                                                  # adds the items
  BASE_URL=... BD_USERNAME=... BD_PASSWORD=... LIST_ID=... python lists-1m-bench.py run [runs=30]

Times are measured end to end at the HTTP client (API + permission engine + SQL), after one warm-up call per scenario.
"""
import json
import os
import statistics
import sys
import time
import urllib.request
import uuid

BASE = os.environ.get("BASE_URL", "http://localhost:5299").rstrip("/")


def call(method, path, body=None, token=None):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", "Bearer " + token)
    with urllib.request.urlopen(req, timeout=120) as r:
        raw = r.read()
        return json.loads(raw) if raw else None


def login():
    r = call("POST", "/api/v1/auth/login", {"username": os.environ["BD_USERNAME"], "password": os.environ["BD_PASSWORD"]})
    return r["accessToken"]


def setup(token):
    call("PUT", "/api/v1/settings", {"bluesite.enabled": True}, token)
    alias = "perf-" + uuid.uuid4().hex[:8]
    call("POST", "/api/v1/sites", {"type": "team", "title": "Z3 1M", "alias": alias, "privacy": "private", "language": "en", "timeZone": "Asia/Ho_Chi_Minh"}, token)
    site = call("GET", f"/api/v1/sites/by-alias/{alias}", token=token)["site"]
    lst = call("POST", f"/api/v1/sites/{site['id']}/lists", {"title": "One million"}, token)["id"]
    call("POST", f"/api/v1/lists/{lst}/columns", {"name": "Status", "type": "choice", "choices": ["New", "Active", "Blocked", "Done"], "isIndexed": True}, token)
    call("POST", f"/api/v1/lists/{lst}/columns", {"name": "Priority", "type": "number", "isIndexed": True}, token)
    call("POST", f"/api/v1/lists/{lst}/columns", {"name": "Due", "type": "date_time", "isIndexed": True}, token)
    call("POST", f"/api/v1/lists/{lst}/views", {"name": "By status", "kind": "list", "personal": False, "isDefault": False,
                                               "columns": ["title", "status", "priority", "due"], "groupBy": "status"}, token)
    print(lst)


def run(token, list_id, runs):
    views = call("GET", f"/api/v1/lists/{list_id}/views", token=token)
    grouped = next(v["id"] for v in views if v["groupBy"] == "status")
    first = call("POST", f"/api/v1/lists/{list_id}/items/query", {"sortBy": "due", "sortDescending": True, "pageSize": 100, "includeTotal": False}, token)
    cursor = first["nextCursor"]
    for _ in range(48):
        cursor = call("POST", f"/api/v1/lists/{list_id}/items/query", {"sortBy": "due", "sortDescending": True, "pageSize": 100, "includeTotal": False, "cursor": cursor}, token)["nextCursor"]
    scenarios = [
        ("default view, 100 rows", {"pageSize": 100, "includeTotal": False}),
        ("status = Active, sort due desc, 100 rows", {"filters": [{"column": "status", "op": "eq", "value": "Active"}], "sortBy": "due", "sortDescending": True, "pageSize": 100, "includeTotal": False}),
        ("priority > 90, sort priority, 100 rows", {"filters": [{"column": "priority", "op": "gt", "value": 90}], "sortBy": "priority", "pageSize": 100, "includeTotal": False}),
        ("due in Nov 2026, sort due, 100 rows", {"filters": [{"column": "due", "op": "ge", "value": "2026-11-01"}, {"column": "due", "op": "lt", "value": "2026-12-01"}], "sortBy": "due", "pageSize": 100, "includeTotal": False}),
        ("page 50 by keyset cursor (sort due desc)", {"sortBy": "due", "sortDescending": True, "pageSize": 100, "includeTotal": False, "cursor": cursor}),
        ("count of status = Active (loaded beside the rows)", {"filters": [{"column": "status", "op": "eq", "value": "Active"}], "pageSize": 1, "includeTotal": True}),
        ("grouped by status (group counts + first 100)", {"viewId": grouped, "pageSize": 100, "includeTotal": False}),
        # The seed gives every 100th item (priority 0) its own ACL for a stranger group: none may come back.
        ("trimmed: priority = 0 (the 1 % with their own ACL)", {"filters": [{"column": "priority", "op": "eq", "value": 0}], "pageSize": 100, "includeTotal": True}),
    ]
    print(f"| Scenario | p50 ms | p95 ms | rows |")
    print(f"|---|---|---|---|")
    for label, body in scenarios:
        call("POST", f"/api/v1/lists/{list_id}/items/query", body, token)
        times = []
        rows = 0
        for _ in range(runs):
            t = time.perf_counter()
            r = call("POST", f"/api/v1/lists/{list_id}/items/query", body, token)
            times.append((time.perf_counter() - t) * 1000)
            rows = len(r["items"])
        times.sort()
        p95 = times[min(len(times) - 1, int(round(0.95 * len(times))) - 1)]
        print(f"| {label} | {statistics.median(times):.0f} | {p95:.0f} | {rows} |")


if __name__ == "__main__":
    token = login()
    if sys.argv[1] == "setup":
        setup(token)
    else:
        run(token, os.environ["LIST_ID"], int(sys.argv[2]) if len(sys.argv) > 2 else 30)
