# PicaTemplate research utilities

These scripts use an optional local legacy costume cache. The cache is not bundled with this repository and its location is intentionally not hard-coded.

Before running a script, set `YEGUO_LEGACY_ASSET_ROOT` to the local legacy project root (the directory containing `cache/h5_costumes`):

```powershell
$env:YEGUO_LEGACY_ASSET_ROOT = "<legacy-project-root>"
python Tools/PicaTemplate/survey_cells.py
```

The scripts resolve the cache as:

`$YEGUO_LEGACY_ASSET_ROOT/cache/h5_costumes`

Pass the variable only in your local shell; do not commit a machine-specific value.
