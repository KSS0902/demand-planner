# Demand Planner

Forecasts next week's sales for a gift shop's top 200 products, turns them into a reorder list,
and sends it to a manager for approval.

Built with React, ASP.NET Core, MySQL and Python (LightGBM), on real sales data.

```mermaid
flowchart LR
  A[Sales records] --> B[clean.ipynb<br/>baseline.ipynb]
  B --> C[Weekly sales]
  C -->|Sunday: training job| D[Saved models<br/>v0001, v0002...]
  D -->|Monday: forecast job| E[(Stored forecast)]
  C --> E
  E --> F[Planner checks<br/>and adjusts]
  F --> G[Manager approves]
  G --> H[Order CSV]
```

## Results

Tested on the last 12 weeks (September to December 2011), after training only on the weeks before them.

| | Error (WAPE) |
|---|---|
| Same as last week | 67.3% |
| Average of the last 4 weeks | 57.1% |
| **LightGBM** | **53.6%** |

WAPE is the total error as a share of total sales. Weekly sales of single products are hard to predict,
partly because many customers are wholesalers who place large, irregular orders.

**A single forecast wasn't enough.** It was 27% too low in total, because it aims for the middle value and
a few very large orders pull the total up. So orders use a *stock level* instead: an amount meant to cover
sales 80% of the time. On the test weeks it covered them **79.3%** of the time.

## What cleaning removed

| Reason | Rows |
|---|---|
| Cancelled invoices | 19,165 |
| Zero or negative quantity | 3,393 |
| Zero or negative price | 2,636 |
| Not a product (postage etc.) | 4,710 |
| Exact duplicates | 11,731 |

The two sheets in the file also overlap in December 2010, so those days are kept once.
Orders cancelled within a day are removed too. One was for 74,215 jars, cancelled 16 minutes later;
left in, the model would have learned from a sale that never happened.

## Run it with Docker

You need [Docker Desktop](https://www.docker.com/products/docker-desktop/), and `clean.csv` and `weekly.pkl` in `ml/data`
(steps 1 to 3 of *First time only*, below). MySQL, .NET and Node.js don't need to be installed.

1. Copy `.env.example` to `.env`, and set a password in it.
2. From the main folder, run:

```
docker compose up --build
```

3. Open http://localhost:8080. The first forecast is ready after about a minute.

| Container | What it does |
|---|---|
| `web` | nginx: serves the React app and passes `/api` on to the API |
| `api` | ASP.NET Core: sign-in, plans and the scheduled jobs |
| `ml` | Python: trains, saves and uses the models |
| `db` | MySQL 8.4 |

Only `web` and `db` can be reached from your computer, and from nowhere else. In Workbench, connect to `127.0.0.1`
port `3307` as `demand_planner`.

- **Stop:** `docker compose down`. The database and models are kept.
- **Start over:** `docker compose down -v` also deletes the database. Do this if you change the password in `.env`,
  because MySQL only reads it the first time.
- **Model commands:** `docker compose exec ml python train.py --list`

This setup is for a demo. It turns on accounts with a known password, so don't put it on a public server as it is.

## Run it without Docker

You need the [.NET SDK](https://dotnet.microsoft.com/download) (9 or 10), [Node.js 22+](https://nodejs.org),
[Python 3.11+](https://www.python.org/downloads/) and [MySQL 8](https://dev.mysql.com/downloads/).

**First time only**

1. Download `online_retail_II.xlsx` from the
   [UCI page](https://archive.ics.uci.edu/dataset/502/online+retail+ii) into `ml/data`.
2. In the `ml` folder, run `pip install -r requirements.txt`.
3. Run all of `clean.ipynb`, then `baseline.ipynb`. They create `clean.csv` and `weekly.pkl` in `ml/data`.
4. Open `api/setup.sql` in MySQL Workbench as root, change `CHANGE_ME` to a password of your own, and run it.
5. In the `api` folder, save the same password. It's kept outside the project, so it can't reach GitHub:

```
dotnet user-secrets set "MySql:Password" "your password"
```

The API creates its tables the first time it runs.

**Every time**, in three terminals:

```
cd ml
python service.py
```
```
cd api
dotnet run
```
```
cd web
npm install
npm run dev
```

The first time, the API trains a model and makes a forecast by itself. This takes up to a minute.

Open http://localhost:5175. The password for both demo accounts is `Demo@12345`.

| Account | Can do |
|---|---|
| `planner` | Create an order plan, change quantities, send it for approval |
| `manager` | Approve or reject it, and run the jobs by hand |

To use both at once, open one in a private window. To start over, stop the API and run
this in Workbench as root: `DROP DATABASE demand_planner; CREATE DATABASE demand_planner CHARACTER SET utf8mb4;`

## Training, versions and scheduled jobs

| Job | Default time | What it does |
|---|---|---|
| Train | Sunday 02:00 | Trains, tests and saves a new model version |
| Forecast | Monday 06:00 | Loads the saved model, forecasts next week and stores the result |

Change the times under `Jobs` in `api/appsettings.json`. They use the computer's own time zone.

- **The API must be running** for jobs to start. If it was off at the set time, the job runs when it's back.
- **Training is skipped when nothing has changed.** Each version stores a fingerprint of its data and settings.
- **A new model must earn its place.** If it doesn't beat the best simple method, it's saved but not used.
- **Forecasts reuse the saved model.** Nothing is trained when a planner makes a plan.
- **Each plan records the model version** behind it. A forecast is remade whenever the version in use changes.

Models are in `ml/models`, one folder per version, with the training date, settings and test results.
From the `ml` folder:

```
python train.py --list         every version, with a * by the one in use
python train.py --use v0001    go back to an earlier version
python train.py --force        train even if nothing has changed
```

**To add new sales:** put the new file in `ml/data`, then run `clean.ipynb` and `baseline.ipynb` again. The next
training job picks it up.

## How it's built

- `ml/model.ipynb` is where the model was developed. `ml/planner.py` is the same model, arranged for the app.
- Every feature uses only earlier weeks. A test changes future sales and checks that no feature moves.
- Settings were chosen with time-based cross-validation, on weeks before the test weeks.
- A plan and its 200 lines are saved together or not at all.
- The database allows one approved plan per week, so the same stock can't be ordered twice. MySQL has no
  partial indexes, so a generated column holds the week only for approved plans, and that column is unique.
- The app signs in to MySQL with its own account, which can use only this database and can't drop tables.

## Tests

```
cd ml
python -m pytest
```

With a fresh database and both services running, from the main folder:

```
python -m pytest tests
```

## Known limits

- **Stock on hand is made up**, because the dataset doesn't include it.
- **Delivery is assumed to arrive before the week starts.** Longer delivery times need a longer forecast.
- **The data ends in December 2011**, so "next week" is always 5 December 2011, and scheduled training is
  skipped until new sales are added.
- **The 80% level is an assumption.** It suits a shop where a missed sale costs about 4 times as much as a
  leftover unit. The app also offers 90% and 95%.
- The training data covers only one earlier autumn, so the model has seen the run-up to Christmas just once.

## Data

Chen, D. (2012). *Online Retail II* [Dataset]. UCI Machine Learning Repository.
https://doi.org/10.24432/C5CG6D. Licensed under CC BY 4.0.
