"""Tests the whole system through the real API.

Start ml/service.py and the API with a fresh database, then run:  python -m pytest tests
To test another address, such as Docker's, set API first: http://localhost:8080/api
"""
import os
import time

import httpx
import pytest

API = os.environ.get("API", "http://localhost:5100/api")


def sign_in(name):
    client = httpx.Client(base_url=API, timeout=120)
    r = client.post("/auth/login", json={"username": name, "password": "Demo@12345"})
    assert r.status_code == 200, r.text
    return client


@pytest.fixture(scope="module")
def planner():
    client = sign_in("planner")
    for _ in range(60):  # the first training and forecast start by themselves
        if client.get("/jobs").json()["forecast"]:
            return client
        time.sleep(1)
    pytest.fail("No forecast after a minute. Is ml/service.py running?")


@pytest.fixture(scope="module")
def manager():
    return sign_in("manager")


def create(planner, level=0.8):
    r = planner.post("/plans", json={"level": level})
    assert r.status_code == 200, r.text
    return r.json()["id"]


def test_orders_are_what_is_missing(planner):
    lines = planner.get(f"/plans/{create(planner)}").json()["lines"]
    assert lines
    for line in lines:
        assert line["suggested"] == max(0, line["needed"] - line["onHand"]) == line["quantity"]


def test_a_higher_level_orders_more(planner):
    units = [planner.get(f"/plans/{create(planner, level)}").json()["plan"]["units"] for level in (0.8, 0.9, 0.95)]
    assert units[0] < units[1] < units[2]


def test_bad_input(planner):
    assert planner.post("/plans", json={"level": 0.7}).status_code == 400
    id = create(planner)
    code = planner.get(f"/plans/{id}").json()["lines"][0]["code"]
    assert planner.put(f"/plans/{id}/lines/{code}", json={"quantity": -1}).status_code == 400
    assert planner.put(f"/plans/{id}/lines/{code}", json={"quantity": 1.5}).status_code == 400
    assert planner.get("/products/NOPE/history").status_code == 404
    assert planner.get("/plans/99999").status_code == 404


def test_roles(planner, manager):
    draft = create(planner)
    assert httpx.get(f"{API}/plans").status_code == 401
    assert manager.post("/plans", json={"level": 0.8}).status_code == 403
    assert manager.get(f"/plans/{draft}").status_code == 404                 # still a draft
    assert planner.post(f"/plans/{draft}/submit").status_code == 204
    assert planner.post(f"/plans/{draft}/decision", json={"approve": True}).status_code == 403


def test_from_draft_to_order(planner, manager):
    id, other = create(planner), create(planner)
    lines = planner.get(f"/plans/{id}").json()["lines"]
    code = lines[0]["code"]
    assert planner.get(f"/plans/{id}/order.csv").status_code == 409          # not approved yet
    assert planner.put(f"/plans/{id}/lines/{code}", json={"quantity": 7}).status_code == 204
    for plan in (id, other):
        assert planner.post(f"/plans/{plan}/submit").status_code == 204
    assert planner.put(f"/plans/{id}/lines/{code}", json={"quantity": 9}).status_code == 409

    decide = lambda plan, **body: manager.post(f"/plans/{plan}/decision", json=body).status_code
    assert decide(id, approve=False) == 400                                  # rejecting needs a reason
    assert decide(id, approve=True) == 204
    assert decide(id, approve=False, comment="Too late") == 409
    assert decide(other, approve=True) == 409                                # one approved plan a week
    assert decide(other, approve=False, comment="Duplicate") == 204
    assert planner.post("/plans", json={"level": 0.8}).status_code == 409

    line = manager.get(f"/plans/{id}").json()["lines"][0]
    assert (line["quantity"], line["suggested"]) == (7, lines[0]["suggested"])
    rows = manager.get(f"/plans/{id}/order.csv").content.decode("utf-8-sig").splitlines()
    assert rows[0] == "Code,Product,Quantity" and rows[1].endswith(",7")


def test_model_and_history(planner):
    model = planner.get("/model").json()
    assert len(model["accuracy"]["weeks"]) == 12
    assert planner.get("/plans/1").json()["plan"]["modelVersion"] == model["version"]
    code = planner.get("/plans/1").json()["lines"][0]["code"]
    assert len(planner.get(f"/products/{code}/history").json()) == 52


def test_jobs(planner, manager):
    before = planner.get("/jobs").json()
    assert {s["job"] for s in before["schedule"]} == {"Train", "Forecast"}
    assert any(r["startedBy"] == "Schedule" for r in before["runs"])
    assert planner.post("/jobs/Train/run").status_code == 403
    assert manager.post("/jobs/Nope/run").status_code == 404
    assert manager.post("/jobs/Train/run").json()["status"] == "Skipped"     # the data hasn't changed
    assert manager.post("/jobs/Forecast/run").json()["status"] == "Done"
    assert planner.get("/jobs").json()["runs"][0]["startedBy"] == "manager"
