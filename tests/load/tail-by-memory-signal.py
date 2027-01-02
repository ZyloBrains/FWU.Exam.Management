# Readiness audit: part of the load-test kit (see README.md).
"""How much of the response-time tail falls in the seconds after SQL Server was told memory was low?

On a developer machine that is short of memory, Windows signals SQL Server, which then empties
its query-plan cache. Every page stalls for a few seconds while queries are compiled again.
This script splits the hold-phase requests of one run by how long after such a signal they
started, so that effect can be told apart from the application's own response times.

Usage: python tail-by-memory-signal.py <label>.requests.csv <label>.memnotify.csv
Both files are written by run-load.ps1 -Csv.
"""
import bisect
import csv
import sys
from datetime import datetime, timedelta


def pct(values, p):
    if not values:
        return float('nan')
    s = sorted(values)
    k = (len(s) - 1) * p / 100.0
    lo = int(k)
    hi = min(lo + 1, len(s) - 1)
    return s[lo] + (s[hi] - s[lo]) * (k - lo)


def parse_k6_time(text):
    # 2027-01-01T15:01:02.123456789+05:45 -> naive local time
    main, _, frac_zone = text.partition('.')
    frac = ''.join(ch for ch in frac_zone.split('+')[0].split('-')[0] if ch.isdigit())[:6] if frac_zone else '0'
    return datetime.strptime(main[:19], '%Y-%m-%dT%H:%M:%S') + timedelta(microseconds=int(frac.ljust(6, '0')))


requests_file, notify_file = sys.argv[1], sys.argv[2]

lows = []
with open(notify_file, newline='') as f:
    for row in csv.reader(f):
        if len(row) >= 2 and row[1].strip() == 'RESOURCE_MEMPHYSICAL_LOW':
            lows.append(datetime.strptime(row[0].strip()[:23], '%Y-%m-%dT%H:%M:%S.%f'))
lows.sort()

rows = []  # (start, end, duration_ms, page)
with open(requests_file, newline='', encoding='utf-8') as f:
    reader = csv.DictReader(f)
    for r in reader:
        if r['metric_name'] != 'http_req_duration':
            continue
        if 'phase=hold' not in (r.get('extra_tags') or ''):
            continue
        end = parse_k6_time(r['timestamp'])
        dur = float(r['metric_value'])
        rows.append((end - timedelta(milliseconds=dur), end, dur, r.get('name') or ''))

if not rows:
    print('no hold-phase requests found')
    sys.exit(1)

first, last = min(r[0] for r in rows), max(r[1] for r in rows)
inside = [l for l in lows if first <= l <= last]
print(f'hold phase: {first:%H:%M:%S} to {last:%H:%M:%S}, {len(rows)} requests; low-memory signals in that window: {len(inside)}')
print('  at: ' + ', '.join(f'{l:%H:%M:%S}' for l in inside))
gaps = [(b - a).total_seconds() for a, b in zip(inside, inside[1:])]
if gaps:
    print('  seconds between them: ' + ', '.join(f'{g:.0f}' for g in gaps))


def seconds_since_low(start, end):
    """Seconds from the latest signal before the request ended to the request's start (0 if it was in flight)."""
    i = bisect.bisect_right(lows, end) - 1
    if i < 0:
        return None
    low = lows[i]
    return max(0.0, (start - low).total_seconds())


tagged = [(seconds_since_low(s, e), d) for s, e, d, _ in rows]
tagged = [(t, d) for t, d in tagged if t is not None]

print('\nresponse time by seconds since the last signal (request start; 0 = in flight when it arrived)')
print(f'{"seconds":>10} {"requests":>9} {"p50":>8} {"p95":>8} {"p99":>8} {"share over 500 ms":>18}')
edges = [0, 0.001, 5, 10, 15, 20, 30, 45, 1e9]
labels = ['in flight', '0-5', '5-10', '10-15', '15-20', '20-30', '30-45', '45+']
for lo, hi, label in zip(edges, edges[1:], labels):
    vals = [d for t, d in tagged if lo <= t < hi]
    if vals:
        slow = sum(1 for v in vals if v > 500) / len(vals)
        print(f'{label:>10} {len(vals):>9} {pct(vals, 50):>8.1f} {pct(vals, 95):>8.1f} {pct(vals, 99):>8.1f} {slow:>17.1%}')

all_vals = [d for _, d in tagged]
print(f'\nall hold-phase requests: n={len(all_vals)} p50={pct(all_vals, 50):.1f} p95={pct(all_vals, 95):.1f} p99={pct(all_vals, 99):.1f}')
for window in (10, 15, 20):
    kept = [d for t, d in tagged if t >= window]
    share = 1 - len(kept) / len(all_vals)
    print(f'excluding requests in flight at a signal or started within {window}s after one ({share:.0%} of requests): '
          f'p50={pct(kept, 50):.1f} p95={pct(kept, 95):.1f} p99={pct(kept, 99):.1f}')
slow_total = sum(1 for d in all_vals if d > 500)
slow_near = sum(1 for t, d in tagged if d > 500 and t < 15)
if slow_total:
    print(f'requests over 500 ms: {slow_total}; of those, in flight at a signal or started within 15s after one: {slow_near} ({slow_near / slow_total:.0%})')
