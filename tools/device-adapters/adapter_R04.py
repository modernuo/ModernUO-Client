"""R04: deterministic retry/candidate races, baked33 and GPU fence retirement."""
from pathlib import Path
import runpy

if __name__=='__main__':
    raise SystemExit(runpy.run_path(str(Path(__file__).with_name('adapter_runtime.py')))['main']('R04'))
