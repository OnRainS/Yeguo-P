import os
from pathlib import Path

def legacy_costume_root() -> Path:
    configured = os.environ.get('YEGUO_LEGACY_ASSET_ROOT')
    if not configured:
        raise RuntimeError('Set YEGUO_LEGACY_ASSET_ROOT to the local legacy project root before running this research utility.')
    root = Path(configured).expanduser() / 'cache' / 'h5_costumes'
    if not root.is_dir():
        raise FileNotFoundError(f'Legacy costume cache not found: {root}')
    return root
