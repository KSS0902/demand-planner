"""Trains a model, saves it as a new version, and uses it if it is good enough.

  python train.py               train, unless nothing has changed
  python train.py --force       train anyway
  python train.py --list        show every version
  python train.py --use v0001   go back to an earlier version

The scheduled job in the API runs the same train() function.
"""
import argparse

from planner import Planner
from registry import Registry, fingerprint


def train(planner, registry, force=False):
    """Returns (status, message). Status is "trained", "skipped" or "rejected"."""
    mark = fingerprint(planner)
    same = next((v for v in registry.versions() if v["fingerprint"] == mark), None)
    if same and not force:
        return "skipped", f"No new sales data since {same['version']} was trained"

    accuracy = planner.accuracy()
    info = registry.save(planner, planner.train(), accuracy)
    result = f"error {accuracy['error']:.1%}, against {accuracy['baselineError']:.1%} for the best simple method"
    if accuracy["error"] >= accuracy["baselineError"]:
        return "rejected", f"{info['version']} was saved but not used: {result}"
    registry.use(info["version"])
    return "trained", f"{info['version']} is now in use: {result}"


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--force", action="store_true")
    p.add_argument("--list", action="store_true")
    p.add_argument("--use", metavar="VERSION")
    a = p.parse_args()
    registry = Registry()
    if a.use:
        try:
            registry.use(a.use)
        except ValueError as error:
            raise SystemExit(error)
        print(f"{a.use} is now in use")
    elif a.list:
        current = registry.current()
        for v in registry.versions():
            mark = "*" if current and v["version"] == current["version"] else " "
            print(f"{mark} {v['version']}  trained {v['trainedAt']}  data up to {v['dataUpTo']}  error {v['accuracy']['error']:.1%}")
    else:
        print(train(Planner.load(), registry, a.force)[1])
