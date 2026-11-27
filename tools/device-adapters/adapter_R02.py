"""R02: JIT/AOT native attachment faults and decode/LRU/worker lifecycles."""
from pathlib import Path
import runpy

if __name__=='__main__':
    raise SystemExit(runpy.run_path(str(Path(__file__).with_name('adapter_runtime.py')))['main']('R02'))
