"""R05: isolated 10000-body/1000-effect routing visit/timing attribution."""
from pathlib import Path
import runpy

if __name__=='__main__':
    raise SystemExit(runpy.run_path(str(Path(__file__).with_name('adapter_runtime.py')))['main']('R05'))
