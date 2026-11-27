"""R01: actual retained GPU mip bytes and paired depth/tie device captures."""
from pathlib import Path
import runpy

if __name__=='__main__':
    raise SystemExit(runpy.run_path(str(Path(__file__).with_name('adapter_runtime.py')))['main']('R01'))
