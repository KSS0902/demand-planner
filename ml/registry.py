"""Keeps every trained model, and remembers which one is in use.

ml/models/
  current.json            {"version": "v0002"}
  v0001/  v0002/ ...      one folder per version, never changed once saved
    level_0.8.txt ...     the trained models, in LightGBM's own text format
    info.json             when it was trained, on what, and how well it did
"""
import hashlib
import json
import os
from datetime import datetime, timezone
from pathlib import Path

import lightgbm
import pandas as pd

from planner import LEVELS, SETTINGS, TEST_WEEKS

MODELS = Path(__file__).resolve().parent / "models"


def fingerprint(planner):
    """Changes whenever the sales data, features or settings change."""
    h = hashlib.sha256(pd.util.hash_pandas_object(planner.weekly).to_numpy().tobytes())
    h.update(json.dumps([list(planner.weekly.columns), planner.columns, SETTINGS, LEVELS, TEST_WEEKS]).encode())
    return h.hexdigest()[:16]


class Registry:
    def __init__(self, folder=MODELS):
        self.folder = Path(folder)

    def versions(self):
        """Information about every saved version, oldest first."""
        return [json.loads(p.read_text()) for p in sorted(self.folder.glob("v*/info.json"))]

    def current(self):
        """Information about the version in use, or None before the first training."""
        try:
            version = json.loads((self.folder / "current.json").read_text())["version"]
        except FileNotFoundError:
            return None
        return json.loads((self.folder / version / "info.json").read_text())

    def load(self, version):
        """The saved models, by stock level."""
        # Python reads and writes these files, because LightGBM itself can't open a path with
        # non-English characters on Windows.
        return {level: lightgbm.Booster(model_str=(self.folder / version / f"level_{level}.txt").read_text(encoding="utf-8"))
                for level in LEVELS}

    def save(self, planner, models, accuracy):
        # Only finished versions count, so a folder left by a failed save is used again.
        numbers = [int(v["version"][1:]) for v in self.versions()]
        version = f"v{max(numbers, default=0) + 1:04d}"
        folder = self.folder / version
        folder.mkdir(parents=True, exist_ok=True)
        for level, model in models.items():
            text = model.booster_.model_to_string()
            (folder / f"level_{level}.txt").write_text(text, encoding="utf-8", newline="\n")
        info = {
            "version": version,
            "trainedAt": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            "dataUpTo": planner.weekly.index[-1].date().isoformat(),
            "columns": planner.columns,
            "settings": SETTINGS,
            "lightgbm": lightgbm.__version__,
            "fingerprint": fingerprint(planner),
            "accuracy": accuracy,
        }
        # Written last, so a half-saved version is never listed.
        (folder / "info.json").write_text(json.dumps(info, indent=2))
        return info

    def use(self, version):
        if not (self.folder / version / "info.json").exists():
            raise ValueError(f"There is no version {version}")
        # Swapped in one step, so a reader never sees a half-written file.
        temporary = self.folder / "current.tmp"
        temporary.write_text(json.dumps({"version": version}))
        os.replace(temporary, self.folder / "current.json")
