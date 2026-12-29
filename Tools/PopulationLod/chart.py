"""Build an offline frame explorer from one or more completed CK3Bench runs."""
import argparse
import csv
from datetime import datetime
import json
from pathlib import Path
import re

from frames import report


def active_samples(rows):
    """Autosave logs replace the start tag while the camera keeps running."""
    active = None
    for row in rows:
        tag = row.get('timing') or ''
        if tag.startswith('start '):
            active = tag[6:]
        elif tag != 'autoSeconds':
            active = None
        if active:
            yield active, row


def system_samples(folder):
    """Match the coarse system sampler to each scene's first start log entry."""
    path = folder / 'system.csv'
    groups, anchors = {}, {}
    if not path.is_file():
        return groups
    with path.open(encoding='utf-8-sig') as source:
        for name, row in active_samples(csv.DictReader(source)):
            try:
                recorded = datetime.fromisoformat(row['logWriteUtc'][:26])
                start = anchors.setdefault(name, recorded)
                at = datetime.fromisoformat(row['utc'][:26])
                busy = int(row['systemBusyPermille'])
            except (ValueError, KeyError, TypeError):
                continue
            if not 0 <= busy <= 1000:
                continue
            t = round((at-start).total_seconds(), 3)
            if t >= 0:
                groups.setdefault(name, []).append([t, busy/10])
    return groups


def collect(folder, label, *, diagnostic=False):
    log = (folder / 'run.log').read_text(encoding='utf-8-sig')
    def number(pattern):
        match = re.search(pattern, log)
        return int(match[1]) if match else None

    rows = report(folder, diagnostic=diagnostic)
    if diagnostic and (folder / 'done.txt').read_text(encoding='utf-8-sig').startswith('FAIL '):
        label = '未通过 · ' + (label or folder.name)
    traces = {}
    cpu = system_samples(folder)
    for name in rows:
        with (folder / (name + '.csv')).open(encoding='utf-8-sig') as source:
            # Don't decimate. Retain exact sample timings and GC adjacency.
            data = [[float(row.get('readyMs', 0)), float(row.get('cameraMs', 0)),
                     float(row['ms']), int(row['gc']), int(row['frame']),
                     int(row.get('civ', -1))] for row in csv.DictReader(source)]
        # The table and the plotted minima must agree at display precision,
        # including cases close to a two-decimal rounding boundary.
        for col, key in enumerate(('readyWorstRolling60fps', 'cameraWorstRolling60fps', 'worstRolling60fps')):
            if len(data) < 60 or key not in rows[name]:
                continue
            window_ms = sum(row[col] for row in data[:60])
            longest = window_ms
            for i in range(60, len(data)):
                window_ms += data[i][col]
                window_ms -= data[i-60][col]
                longest = max(longest, window_ms)
            rows[name][key] = 60000/longest
        traces[name] = dict(metrics=rows[name], frames=data, cpu=cpu.get(name, []))
    return dict(id=folder.name, label=label or folder.name,
                width=number(r'screen=(\d+)x'), height=number(r'screen=\d+x(\d+)'),
                initial=number(r'\bciv=(\d+)'), target=number(r'screen=.*?\bcap=(-?\d+)'),
                actors=number(r'screen=.*?\bactors=(\d+)'), scenes=traces)


def render(pairs, out, *, diagnostic=False):
    runs = [collect(folder, label, diagnostic=diagnostic) for folder, label in pairs]
    body = json.dumps(runs, ensure_ascii=False, allow_nan=False, separators=(',', ':'))
    doc = Path(__file__).with_name('chart-template.html').read_text(encoding='utf-8')
    assert doc.count('/*DATA*/') == 1
    out.write_text(doc.replace('/*DATA*/', body.replace('<', r'\u003c')), encoding='utf-8')
    return sum(len(scene['frames']) for run in runs for scene in run['scenes'].values())


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folders', type=Path, nargs='+')
    parser.add_argument('-o', '--out', type=Path, default=Path('逐帧实测.html'))
    parser.add_argument('--label', action='append', default=[])
    parser.add_argument('--include-failed', action='store_true',
                        help='Also display failed runs as labelled diagnostics, with complete camera samples required')
    args = parser.parse_intermixed_args()
    if args.label and len(args.label) != len(args.folders):
        parser.error('Supply one --label per folder or omit all labels')
    names = args.label or [None] * len(args.folders)
    count = render(list(zip(args.folders, names)), args.out, diagnostic=args.include_failed)
    print(f'{count:,} samples in {args.out}')
