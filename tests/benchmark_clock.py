"""Wall-clock benchmark; run from the project root, outside other CPU-heavy work."""
import json
from pathlib import Path
import sys
import tempfile
import time
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT))
from tests.test_worker import Worker

results=[]
for multiplier in (1,4):
    with tempfile.TemporaryDirectory() as data:
        worker=Worker(data)
        try:
            worker.until(lambda m:m['type']=='ready')
            worker.send(op='settings',changes={'40':0})
            worker.until(lambda m:m['type']=='settings_result')
            worker.send(op='speed',value=multiplier)
            worker.send(op='load',text='M100\nM3S740\n'+'G1X1F2000\nG1X0\n'*100+'M30')
            worker.send(op='start')
            first=worker.until(lambda m:m['type']=='state' and m['running'])
            start=time.perf_counter()
            end=worker.until(lambda m:m['type']=='state' and m['simSeconds']-first['simSeconds']>=2)
            wall=time.perf_counter()-start;virtual=end['simSeconds']-first['simSeconds']
            results.append({'requested':multiplier,'actual':round(virtual/wall,2),'wallSeconds':round(wall,3),
                            'firmwareSeconds':round(virtual,3),'engine':end['engine'],'pwm':end['pwm'],'overrides':end['overrides']})
        finally:worker.close()
output=ROOT/'artifacts/firmware-clock-benchmark.json';output.parent.mkdir(exist_ok=True)
output.write_text(json.dumps(results,indent=2),encoding='utf-8')
print(json.dumps(results,indent=2))
