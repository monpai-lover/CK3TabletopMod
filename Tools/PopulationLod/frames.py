"""Summarize consecutive, untrimmed CK3Bench frame samples. Python 3.9+."""
import argparse
import csv
import json
import math
from pathlib import Path
import re
import statistics


def percentile(values, q):
    a = sorted(values)
    return a[max(0, math.ceil(len(a) * q)-1)]


def render_stats(samples, moment):
    span = [s[moment + 'Ms'] for s in samples]
    if any(s[moment + 'Frame'] != s['frame'] - 1 for s in samples):
        raise ValueError(f'Out-of-order {moment} interval')
    if not all(math.isfinite(t) and t > 0 for t in span):
        raise ValueError(f'Invalid {moment} interval')
    slowest = sorted(span, reverse=True)[:math.ceil(len(span) * .01)]
    prefix = [0]
    for ms in span:
        prefix.append(prefix[-1] + ms)
    rolling = [60000/(prefix[i] - prefix[i-60]) for i in range(60, len(prefix))]
    fields = dict(Fps=1000/statistics.mean(span), Slow1=1000/statistics.mean(slowest),
                  Seconds=sum(span)/1000, Under50fpsFrames=sum(t>20 for t in span),
                  WorldSecondsPerSecond=sum(s['sim'] for s in samples)*1000/sum(span),
                  P50=statistics.median(span), P95=percentile(span,.95), P99=percentile(span,.99),
                  P999=percentile(span,.999),
                  Over60Pct=100*sum(t>1000/60 for t in span)/len(span),
                  Over20Pct=100*sum(t>20 for t in span)/len(span), Worst=max(span),
                  Over33=sum(t>1000/30 for t in span), Over50=sum(t>50 for t in span),
                  Over100=sum(t>100 for t in span))
    if rolling:
        fields['WorstRolling60fps'] = min(rolling)
        fields['RollingUnder60pct'] = 100*sum(x<60 for x in rolling)/len(rolling)
        fields['RollingUnder59pct'] = 100*sum(x<59 for x in rolling)/len(rolling)
    # Camera/end-of-frame intervals end between two consecutive LateUpdates.
    # Mark nearby collections for diagnosis only, never remove those frames.
    nearby = [bool(s['gc'] or (i and samples[i-1]['gc'])) for i,s in enumerate(samples)]
    fields['Over33NearGc'] = sum(t>1000/30 and flag for t,flag in zip(span,nearby))
    fields['OverBudgetMs'] = sum(max(0,t-1000/60) for t in span)
    return {moment+k:v for k,v in fields.items()}


def summarize(path, *, speed=None, minimum=0, every_population=False, resident_floor=None):
    with path.open(encoding='utf-8-sig') as f:
        samples = [{k: float(v) for k, v in row.items()} for row in csv.DictReader(f)]
    if not samples or any(x['frame'] != samples[0]['frame'] + i for i, x in enumerate(samples)):
        raise ValueError(f'Missing frame at {path}')
    frame = [x['ms'] for x in samples]
    sim = [x['sim'] for x in samples]
    if not all(math.isfinite(t) and t > 0 for t in sim + frame):
        raise ValueError(f'Invalid timing or paused simulation at {path}')
    if speed is not None and any(abs(v-.02*speed)>.00001 for v in sim):
        raise ValueError(f'Incorrect world clock step at {path}, expected native x{speed}')
    if every_population and any(not math.isfinite(s.get('civ',-1)) or s.get('civ',-1)<minimum
                                or not s['civ'].is_integer() for s in samples):
        raise ValueError(f'Population missing or below {minimum} at {path}')
    if resident_floor is not None:
        for row in samples:
            count=row.get('residents',-1)
            if (not math.isfinite(count) or not count.is_integer() or count < resident_floor or
                    (row.get('civ',-1)>=0 and count > row['civ'])):
                raise ValueError(f'Invalid or insufficient LOD residents at {path} frame {row["frame"]}')
    last=0
    for s in samples:
        if not math.isfinite(s['t']) or abs((s['t']-last)*1000-s['ms'])>.011:
            raise ValueError(f'Invalid timeline at {path}')
        last=s['t']
    if abs(sum(frame)/1000-samples[-1]['t']) > .001:
        raise ValueError(f'Duration inconsistent at {path}')
    tails = sorted(frame, reverse=True)[:math.ceil(len(frame) * .01)]
    result = {
        'frames':len(frame), 'seconds':sum(frame)/1000, 'simSeconds':sum(sim),
        'firstFrame':samples[0]['frame'], 'lastFrame':samples[-1]['frame'],
        'fps':1000/statistics.mean(frame), 'slow1fps':1000/statistics.mean(tails),
        'p50':statistics.median(frame),'p95':percentile(frame,.95),
        'p99':percentile(frame,.99), 'worst':max(frame),
        'over60pct':100*sum(x>1000/60 for x in frame)/len(frame),
        'over33':sum(x>1000/30 for x in frame), 'over50':sum(x>50 for x in frame),
        'gc':sum(s['gc'] for s in samples),
        'worstWithoutGc':max((s['ms'] for s in samples if not s['gc']), default=0),
        'over33WithGc':sum(s['ms'] > 1000/30 and bool(s['gc']) for s in samples)
    }
    for field in ('camera','ready'):
        if field+'Ms' in samples[0]:
            result.update(render_stats(samples,field))
    if 'gameplay' in samples[0]:
        if any(s['gameplay'] not in (0,1) for s in samples):
            raise ValueError(f'Invalid native render mode at {path}')
        result['detailFrames'] = sum(s['gameplay']==1 for s in samples)
    if "civ" in samples[0]:
        result["minCiv"] = min(s['civ'] for s in samples if s['civ'] >= 0)
        result["populationChecks"] = sum(s['civ'] >= 0 for s in samples)
        result["maxDrawn"] = max(s['walkers'] for s in samples)
        result["meanDrawn"] = statistics.mean(s['walkers'] for s in samples)
    result["over20pct"] = 100*sum(x>20 for x in frame)/len(frame)
    if resident_floor is not None:
        result['minResidents']=int(min(s['residents'] for s in samples))
        result['residentChecks']=len(samples)
    if 'workingMiB' in samples[0]:
        result['peakWorkingMiB'] = max(s['workingMiB'] for s in samples)
        result['meanMainCyclesMillion'] = statistics.mean(s['mainCycles'] for s in samples)/1e6
    if 'monoUsedKiB' in samples[0]:
        result['peakMonoMiB'] = max(s['monoUsedKiB'] for s in samples)/1024
        result['positiveMonoKiBPerFrame'] = sum(max(0,b['monoUsedKiB']-a['monoUsedKiB'])
            for a,b in zip(samples,samples[1:]))/len(samples)
    # Duration of every rolling 60-frame window, including the slowest.
    if len(frame)>=60:
        t = [0] + [x['t'] for x in samples]
        rolling = [60/(t[i]-t[i-60]) for i in range(60,len(t))]
        result['worstRolling60fps'] = min(rolling)
        result['rollingUnder60pct'] = 100*sum(x<60 for x in rolling)/len(rolling)
    for k in ('update','simulation','units','buildings','cities','visibleCost','render'):
        result[k] = statistics.mean(s[k] for s in samples)
    result['outside'] = statistics.mean(frame)-result['update']
    return {k:round(v,3) for k,v in result.items()}


def validate_trace(folder, name, log, config, row):
    def phase(prefix):
        found=[line for line in log.splitlines() if line.startswith(prefix+' '+name+' ')]
        if len(found)!=1:
            raise ValueError(f'Expected one {prefix} of {folder}/{name}')
        return dict(re.findall(r'\b(\w+)=([^ ]+)',found[0]))
    start=phase('start')
    end=phase('end')
    try:
        frames=row['frames']
        step=config['speed']*.02
        target=config['cap']
        pacing=int(start['pacingHz'])
        cap=int(start['cap'])
        if not ((pacing==0 and cap==target) or (target==60 and pacing==60 and cap==-1)):
            raise ValueError(f'Wrong frame target at {folder}/{name}')
        if row['firstFrame']!=int(start['frame'])+1 or int(end['frames'])!=frames:
            raise ValueError(f'Frame range mismatch at {folder}/{name}')
        if config.get('requireLod') and (row['populationChecks']!=frames or
                min(int(start['population']),row['minCiv'])!=int(end['minimum']) or
                int(end['minimum'])<config['minPopulation']):
            raise ValueError(f'Population range mismatch at {folder}/{name}')
        if row['seconds']<config['seconds'] or abs(float(end['seconds'])-row['seconds'])>.0011:
            raise ValueError(f'Incomplete phase at {folder}/{name}')
        if not math.isclose(float(end['sim']),step*frames,abs_tol=.0001+frames*1e-7):
            raise ValueError(f'Incorrect elapsed simulation at {folder}/{name}')
        # These two spans have different boundaries from LateUpdate.
        # Check each sum against its independent pair of timestamps.
        for key in ('cameraSeconds','readySeconds','seconds'):
            if not math.isclose(float(end[key]),row[key],abs_tol=.0011):
                raise ValueError(f'Inconsistent {key} at {folder}/{name}')
    except KeyError as exc:
        raise ValueError(f'Missing {exc} at {folder}/{name}') from exc


def report(folder, *, diagnostic=False):
    done=folder/'done.txt'
    outcome=done.read_text(encoding='utf-8-sig') if done.is_file() else ''
    if not outcome.startswith('PASS') and not (diagnostic and outcome.startswith('FAIL ')):
        raise ValueError(f'Run has not passed or is still running at {folder}')
    log=(folder/'run.log').read_text(encoding='utf-8-sig')
    manifest=folder/'inputs.json'
    config=json.loads(manifest.read_text(encoding='utf-8-sig')) if manifest.exists() and not diagnostic else {}
    speed=config.get('speed')
    minimum=config.get('minPopulation',0)
    current=config.get('traceVersion',1)>=2
    status=folder/'exit.txt'
    if not diagnostic and (status.is_file() or (current and config.get('exitRequired',True))):
        if not status.is_file() or status.read_text(encoding='utf-8-sig').strip()!='0':
            raise ValueError(f'Unconfirmed or failed game exit at {folder}')
    strict=(minimum>=1000000 or current) and bool(config.get('requireLod'))
    if speed is not None:
        expected=f'nativeSpeed=x{speed} multiplier={speed} ticks=1 renderSkip=False expectedStep={speed*.02:.2f}'
        if speed not in (1,5) or expected not in log.splitlines():
            raise ValueError(f'Native speed setting mismatch at {folder}')
    floor=None
    if config.get('traceVersion',1)>=3:
        floor=config.get('minResidents')
        if type(floor) is not int or floor<0 or (floor>0 and not strict):
            raise ValueError(f'Invalid resident requirement at {folder}')
    data = {name:summarize(folder/(name+'.csv'),speed=speed,minimum=minimum,
                           every_population=strict,resident_floor=floor)
            for name in ('town','pan','overview','zoom','circuit')
            if (folder/(name+'.csv')).exists()}
    if not data:
        raise ValueError(f'No samples at {folder}')
    if speed is not None and config.get('phases',len(data))!=len(data):
        raise ValueError(f'Missing benchmark phases at {folder}')
    if current:
        phases=['circuit'] if config.get('circuit') else ['town','pan','overview','zoom'][:config['phases']]
        if list(data)!=phases:
            raise ValueError(f'Unexpected phases at {folder}')
    for name, row in data.items():
        if current:
            validate_trace(folder,name,log,config,row)
            if config.get('closeOnly') and (name!='circuit' or row.get('detailFrames')!=row['frames']):
                raise ValueError(f'Missing detailed frames at {folder}/{name}')
            row['exitChecked']=status.is_file()
        if strict and ('readyFps' not in row or 'cameraFps' not in row):
            raise ValueError(f'Missing end-of-frame timestamps at {folder}/{name}')
        match=re.search(rf'^end {name} frames=(\d+) .*?cameraFrames=(\d+)',log,re.M)
        if not match or int(match[1])!=row['frames'] or int(match[2])!=row['frames']:
            raise ValueError(f'Missing camera renders at {folder}/{name}')
    return data


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('folders',type=Path,nargs='+')
    parser.add_argument('--json',action='store_true')
    args=parser.parse_args()
    if args.json:
        print(json.dumps({folder.name:report(folder) for folder in args.folders},
                         ensure_ascii=False,indent=2))
        raise SystemExit()
    for folder in args.folders:
        data = report(folder)
        keys='fps slow1fps p50 p95 p99 worst over60pct over33 over50 gc update simulation units buildings cities visibleCost render outside'.split()
        print(folder.name,' '.join(keys))
        for name,row in data.items():
            print('{:9s}'.format(name),' '.join(str(round(row[k],2)) for k in keys))
            if 'readyFps' in row:
                print('  render fps, 1% low, p99, worst, rolling60, >33 ms:',
                      *(row['ready'+k] for k in ('Fps','Slow1','P99','Worst','WorstRolling60fps','Over33')
                        if 'ready'+k in row))
