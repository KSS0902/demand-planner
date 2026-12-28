"""The model from model.ipynb, arranged as functions so the web app can use it.

Same features, same settings, same made-up stock: at level 0.8 the orders match the notebook.
"""
from pathlib import Path

import numpy as np
import pandas as pd
from lightgbm import LGBMRegressor

DATA = Path(__file__).resolve().parent / "data"
TEST_WEEKS = 12
LEVELS = (0.8, 0.9, 0.95)  # the stock levels a planner can choose
SETTINGS = dict(n_estimators=300, learning_rate=0.05, num_leaves=15, min_child_samples=50, random_state=7, verbose=-1)


def require_data():
    for name in ("weekly.pkl", "clean.csv"):
        if not (DATA / name).exists():
            raise SystemExit(f"ml/data/{name} is missing. Run clean.ipynb, then baseline.ipynb.")


def build_features(weekly):
    """One table per feature. Each uses only weeks BEFORE the one being predicted."""
    return {
        "last_week": weekly.shift(1),
        "two_weeks_ago": weekly.shift(2),
        "average_4": weekly.rolling(4).mean().shift(1),
        "average_12": weekly.rolling(12).mean().shift(1),
        "same_week_last_year": weekly.shift(52),
    }


def to_rows(weekly):
    """One row per product and week, with the features and, where known, the sales."""
    data = pd.DataFrame({name: table.unstack() for name, table in build_features(weekly).items()})
    data["week_of_year"] = data.index.get_level_values("week").isocalendar().week.to_numpy(dtype=int)
    data["sales"] = weekly.unstack()
    return data.dropna(subset=["average_12"])


def wape(actual, forecast):
    """Total error as a share of total sales. 0 is perfect."""
    return float((actual - forecast).abs().sum() / actual.sum())


class Planner:
    def __init__(self, weekly, names):
        self.weekly = weekly
        self.names = names.reindex(weekly.columns).fillna("Unnamed product")
        self.next_week = weekly.index[-1] + pd.Timedelta(weeks=1)
        # Adding an empty week lets next week's features come from the same code as all the others.
        weeks = weekly.index.append(pd.DatetimeIndex([self.next_week])).rename("week")
        rows = to_rows(weekly.reindex(weeks))
        is_next = rows.index.get_level_values("week") == self.next_week
        self.known = rows[~is_next]
        self.coming = rows[is_next].droplevel("week").reindex(weekly.columns)
        self.columns = [c for c in rows.columns if c != "sales"]

    @classmethod
    def load(cls):
        require_data()
        names = pd.read_csv(DATA / "clean.csv", usecols=["StockCode", "Description"], dtype=str)
        return cls(pd.read_pickle(DATA / "weekly.pkl"), names.dropna().groupby("StockCode")["Description"].last())

    def fit(self, rows, **objective):
        return LGBMRegressor(**SETTINGS, **objective).fit(rows[self.columns], np.log1p(rows["sales"]))

    def predict(self, model, rows):
        """Works with a newly trained model or one loaded from a file."""
        return np.expm1(model.predict(rows[self.columns])).clip(min=0)

    def train(self):
        """The models for real use, one per stock level, trained on every week we have."""
        return {level: self.fit(self.known, objective="quantile", alpha=level) for level in LEVELS}

    def needed(self, model):
        """Units that should cover next week's sales, for every product. No training happens here."""
        return pd.Series(np.ceil(self.predict(model, self.coming)), index=self.coming.index).astype(int)

    def demo_stock(self):
        """MADE UP: the dataset has no stock levels."""
        random = np.random.default_rng(7)
        return (self.coming["average_4"] * random.uniform(0, 2, len(self.coming))).round().astype(int)

    def history(self, code, weeks=52):
        return self.weekly[code].iloc[-weeks:]

    def accuracy(self):
        """Tests the model on the last 12 weeks, after training only on the weeks before them."""
        start = self.weekly.index[-TEST_WEEKS]
        is_test = self.known.index.get_level_values("week") >= start
        train, test = self.known[~is_test], self.known[is_test]
        test = test.assign(
            forecast=self.predict(self.fit(train, objective="regression_l1"), test),
            **{f"stock_{level}": self.predict(self.fit(train, objective="quantile", alpha=level), test)
               for level in LEVELS})
        by_week = test.groupby("week")[["sales", "forecast"]].sum()
        total = test["sales"].sum()
        return {
            "products": len(self.weekly.columns),
            "error": wape(test["sales"], test["forecast"]),
            "baselineError": min(wape(test["sales"], test["average_4"]), wape(test["sales"], test["last_week"])),
            "bias": float(test["forecast"].sum() / total - 1),
            "levels": [{
                "level": level,
                "hadEnough": float((test["sales"] <= test[f"stock_{level}"]).mean()),
                "missed": float((test["sales"] - test[f"stock_{level}"]).clip(lower=0).sum() / total),
                "leftOver": float((test[f"stock_{level}"] - test["sales"]).clip(lower=0).sum() / total),
            } for level in LEVELS],
            "weeks": [{"week": w.date().isoformat(), "sales": int(r.sales), "forecast": round(r.forecast)}
                      for w, r in by_week.iterrows()],
        }
