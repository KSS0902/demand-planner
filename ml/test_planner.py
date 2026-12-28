"""Uses made-up sales, so it runs without the dataset."""
import numpy as np
import pandas as pd
import pytest

from planner import Planner, build_features


@pytest.fixture(scope="module")
def weekly():
    r = np.random.default_rng(3)
    weeks = pd.date_range("2009-12-07", periods=104, freq="7D", name="week")
    codes = pd.Index([f"P{i}" for i in range(40)], name="StockCode")
    sales = r.poisson(r.lognormal(4, .6, 40) * r.lognormal(0, .5, (104, 40)))
    return pd.DataFrame(sales, index=weeks, columns=codes)


@pytest.fixture(scope="module")
def planner(weekly):
    return Planner(weekly, pd.Series({"P0": "Mug"}))


def test_features_never_see_the_future(weekly):
    """Changing a week's sales must not change that week's features, or any earlier ones."""
    changed = weekly.copy()
    changed.iloc[80:] += 1000
    for name, table in build_features(weekly).items():
        pd.testing.assert_frame_equal(table.iloc[:81], build_features(changed)[name].iloc[:81])


def test_next_week_uses_the_latest_sales(weekly, planner):
    assert planner.next_week == weekly.index[-1] + pd.Timedelta(weeks=1)
    assert (planner.coming["last_week"] == weekly.iloc[-1]).all()
    assert (planner.coming["same_week_last_year"] == weekly.iloc[-52]).all()
    assert np.allclose(planner.coming["average_4"], weekly.iloc[-4:].mean())


def test_a_higher_level_means_more_stock(planner):
    units = [planner.needed(model).sum() for model in planner.train().values()]
    assert units == sorted(units) and units[0] < units[-1]


def test_accuracy_is_measured_on_twelve_weeks(planner):
    result = planner.accuracy()
    assert len(result["weeks"]) == 12
    assert 0 < result["error"] < 1
    had_enough = [level["hadEnough"] for level in result["levels"]]
    assert had_enough == sorted(had_enough)


def test_missing_names_are_filled(planner):
    assert planner.names["P0"] == "Mug" and planner.names["P1"] == "Unnamed product"
