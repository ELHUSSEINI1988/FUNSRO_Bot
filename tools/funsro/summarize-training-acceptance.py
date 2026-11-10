"""Read minimized existing Trial events only; never launches a bot/client or sends input.

The operator must separately verify character identity, actual UI counter deltas and Stop.
Expected counts reconstructed here are NOT a replacement for observed Statistics values.
"""
import argparse
from datetime import datetime, timezone
import json
from pathlib import Path

KINDS = {'UserStartedBoundedTraining', 'ServerSelectionConfirmed', 'ServerPlayerHitConfirmed',
         'ServerTargetHP', 'BoundedStop', 'TrainingStoppedConnectionRetained'}

def summarize(lines, pid, after, simulation=False):
    selected_run = None
    damaged, deaths, credited, selected = set(), set(), set(), set()
    hits, hp_zero = [], []
    stopped = retained = False
    for line in lines:
        marker = '[FunSRO.Trial] '
        if marker not in line: continue
        try: event = json.loads(line.split(marker, 1)[1])
        except (ValueError, TypeError): continue
        if event.get('kind') not in KINDS or event.get('botPid') != pid: continue
        if event.get('offline') is not False and not simulation: continue
        try: stamp = datetime.fromisoformat(event['utc'].replace('Z', '+00:00'))
        except (ValueError, KeyError, TypeError): continue
        if stamp < after: continue
        if event['kind'] == 'UserStartedBoundedTraining' and selected_run is None:
            selected_run = event.get('runId')
        if not selected_run or event.get('runId') != selected_run: continue
        data, kind = event.get('data', {}), event['kind']
        uid = data.get('targetId')
        if kind == 'ServerSelectionConfirmed': selected.add(uid)
        if kind == 'ServerPlayerHitConfirmed' and data.get('allowed') is True and data.get('damage', 0) > 0:
            damaged.add(uid)
            hits.append({k: data.get(k) for k in ('actionId','skillId','targetId','damage','dead','observedMs')})
            if data.get('dead') is True: deaths.add(uid); credited.add(uid)
        if kind == 'ServerTargetHP' and data.get('hp') == 0:
            deaths.add(uid); hp_zero.append(uid)
        if kind == 'BoundedStop': stopped = True
        if kind == 'TrainingStoppedConnectionRetained': retained = data.get('ready') is True
    return dict(mode='OFFLINE_SIMULATION' if simulation else 'LIVE_LOG_RECONSTRUCTION', runId=selected_run,
                expectedTargetsDefeated=len(damaged & deaths), expectedPlayerCredited=len(damaged & credited),
                targetUIDs=sorted(damaged & deaths), selectedUIDs=sorted(x for x in selected if x is not None),
                zeroHpReports=len(hp_zero), correlatedHits=hits, stopObserved=stopped, readyRetained=retained,
                actualStatisticsCounterComparison='NOT_OBSERVED_BY_THIS_TOOL', finalAcceptance='PENDING_UI_AND_LIVE_VALIDATION')

def self_test():
    def row(kind, data, **extra):
        return '[FunSRO.Trial] '+json.dumps(dict(kind=kind,data=data,botPid=7,offline=True,runId='fixture',utc='2026-10-28T00:00:00Z',**extra))
    start=row('UserStartedBoundedTraining', {})
    hit=row('ServerPlayerHitConfirmed',dict(actionId=11,skillId=952,targetId=42,damage=10,dead=False,allowed=True))
    zero=row('ServerTargetHP',dict(targetId=42,hp=0))
    after=datetime(2026,10,28,tzinfo=timezone.utc)
    assert summarize([start,zero],7,after,True)['expectedTargetsDefeated']==0
    result=summarize([start,hit,zero,zero],7,after,True)
    assert result['expectedTargetsDefeated']==1 and result['expectedPlayerCredited']==0
    fatal=row('ServerPlayerHitConfirmed',dict(actionId=11,skillId=952,targetId=42,damage=10,dead=True,allowed=True))
    result=summarize([start,hit,zero,fatal,fatal],7,after,True)
    assert result['expectedTargetsDefeated']==1 and result['expectedPlayerCredited']==1
    assert summarize([start,hit,fatal],8,after,True)['runId'] is None
    assert summarize([start,hit,fatal],7,after,False)['runId'] is None
    assert summarize([start,hit,fatal],7,datetime(2026,10,29,tzinfo=timezone.utc),True)['runId'] is None
    print('ACCEPTANCE_SUMMARIZER_SELF_TEST_PASS cases=6; synthetic only')

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--self-test',action='store_true')
    parser.add_argument('--log',type=Path)
    parser.add_argument('--pid',type=int)
    parser.add_argument('--after-utc',help='Explicit new trial boundary, e.g. 2026-10-28T13:00:00Z')
    parser.add_argument('--output',type=Path)
    args=parser.parse_args()
    if args.self_test: self_test()
    else:
        if not(args.log and args.pid and args.after_utc and args.output): parser.error('log, pid, after-utc and output are required')
        boundary=datetime.fromisoformat(args.after_utc.replace('Z','+00:00'))
        if boundary.tzinfo is None: parser.error('after-utc must include a UTC offset')
        result=summarize(args.log.read_text(encoding='utf-8-sig',errors='replace').splitlines(),args.pid,boundary)
        args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
        print('Wrote minimized evidence summary; actual Statistics comparison remains required.')
