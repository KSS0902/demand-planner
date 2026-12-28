"""Saving, versioning and reusing models."""
import pandas as pd
import pytest

import train as training
from planner import Planner
from registry import Registry
from test_planner import planner, weekly  # noqa: F401 (shared made-up data)


@pytest.fixture
def registry(tmp_path):
    return Registry(tmp_path / "ドキュメント" / "models")  # any folder name must work


def good(planner):
    """Made-up data gives an unpredictable score, so tests set the one they need."""
    return {"error": 0.4, "baselineError": 0.5}


def test_a_saved_model_forecasts_the_same(planner, registry):
    models = planner.train()
    info = registry.save(planner, models, good(planner))
    for level, loaded in registry.load(info["version"]).items():
        assert (planner.needed(loaded) == planner.needed(models[level])).all()


def test_versions_and_going_back(planner, registry, monkeypatch):
    monkeypatch.setattr(Planner, "accuracy", good)
    assert registry.current() is None
    assert training.train(planner, registry)[0] == "trained"
    assert training.train(planner, registry)[0] == "skipped"             # same data
    assert training.train(planner, registry, force=True)[0] == "trained"
    assert registry.current()["version"] == "v0002"
    registry.use("v0001")
    assert registry.current()["version"] == "v0001"
    assert training.train(planner, registry)[0] == "skipped"             # the schedule doesn't undo that
    with pytest.raises(ValueError):
        registry.use("v0009")


def test_a_failed_save_is_cleaned_up(planner, registry, monkeypatch):
    monkeypatch.setattr(Planner, "accuracy", good)
    (registry.folder / "v0001").mkdir(parents=True)                      # empty, as after a crash
    assert registry.versions() == [] and registry.current() is None
    assert training.train(planner, registry)[0] == "trained"
    assert registry.current()["version"] == "v0001"
    assert (planner.needed(registry.load("v0001")[0.8]) > 0).any()


def test_new_sales_mean_a_new_model(planner, weekly, registry, monkeypatch):
    monkeypatch.setattr(Planner, "accuracy", good)
    training.train(planner, registry)
    longer = pd.concat([weekly, weekly.iloc[-1:].set_axis([weekly.index[-1] + pd.Timedelta(weeks=1)])]).rename_axis("week")
    assert training.train(Planner(longer, planner.names), registry)[0] == "trained"
    assert registry.current()["version"] == "v0002"


def test_a_worse_model_is_not_used(planner, registry, monkeypatch):
    monkeypatch.setattr(Planner, "accuracy", good)
    training.train(planner, registry)
    monkeypatch.setattr(Planner, "accuracy", lambda self: {"error": 0.6, "baselineError": 0.5})
    assert training.train(planner, registry, force=True)[0] == "rejected"
    assert registry.current()["version"] == "v0001"
    assert len(registry.versions()) == 2                                 # still kept, for inspection
