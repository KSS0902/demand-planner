"""The forecasting service. The API calls it; browsers never do.

Training happens only in POST /train. Forecasts always come from the saved model.
"""
import os
from threading import Lock

import uvicorn
from fastapi import FastAPI, HTTPException

from planner import DATA, LEVELS, Planner, require_data
from registry import Registry
from train import train

app = FastAPI(title="Demand forecasts")
registry = Registry()
lock = Lock()  # one training or data reload at a time
loaded = {"data": None, "planner": None, "version": None, "models": None}


def get_planner():
    """The sales data. Read again only when the files change."""
    with lock:
        stamp = [(DATA / name).stat().st_mtime_ns for name in ("weekly.pkl", "clean.csv")]
        if loaded["data"] != stamp:
            loaded.update(planner=Planner.load(), data=stamp)
        return loaded["planner"]


def get_info():
    info = registry.current()
    if info is None:
        raise HTTPException(503, "No model has been trained yet")
    return info


def get_models(planner):
    """The saved models in use. Read from disk only when the version changes."""
    info = get_info()
    if info["columns"] != planner.columns:
        raise HTTPException(503, f"{info['version']} was trained with different features. Train a new model.")
    with lock:
        if loaded["version"] != info["version"]:
            loaded.update(models=registry.load(info["version"]), version=info["version"])
        return info["version"], loaded["models"]


@app.post("/train")
def run_training():
    planner = get_planner()
    with lock:
        status, message = train(planner, registry)
    return {"status": status, "message": message}


@app.get("/forecast")
def forecast():
    planner = get_planner()
    version, models = get_models(planner)
    stock = planner.demo_stock()
    needed = {level: planner.needed(model) for level, model in models.items()}
    return {
        "week": planner.next_week.date().isoformat(),
        "modelVersion": version,
        "products": [{"code": code, "name": planner.names[code], "onHand": int(stock[code])} for code in stock.index],
        "levels": [{"level": level, "needed": {code: int(n) for code, n in needed[level].items()}} for level in LEVELS],
    }


@app.get("/model")
def model():
    info = get_info()
    return {key: info[key] for key in ("version", "trainedAt", "dataUpTo", "accuracy")}


@app.get("/products/{code}/history")
def history(code: str):
    planner = get_planner()
    if code not in planner.weekly.columns:
        raise HTTPException(404, "Unknown product")
    return [{"week": week.date().isoformat(), "sales": int(units)} for week, units in planner.history(code).items()]


if __name__ == "__main__":
    require_data()  # so missing files are reported now, not on the first request
    print("Loading the sales data...")
    get_planner()
    # This computer only, unless Docker says otherwise.
    uvicorn.run(app, host=os.environ.get("HOST", "127.0.0.1"), port=8002)
