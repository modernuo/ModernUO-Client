"""R03: four independently locked staff clients and an externally driven nodev."""
from pathlib import Path
import runpy

if __name__=='__main__':
    raise SystemExit(runpy.run_path(str(Path(__file__).with_name('adapter_runtime.py')))['main']('R03'))
