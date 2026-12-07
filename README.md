# Spend Intelligence

Give it a bank statement and it does three things with ML.NET:

1. **Names the category** of every transaction from its narration text (multi-class classification).
2. **Flags unusual spends**: amounts far outside what you normally spend in that category (spike detection).
3. **Forecasts the next 30 days** of spend, with a range (Singular Spectrum Analysis).

One ASP.NET Core app serves the API and a small React page. Open the page with `?sample` to see a sample statement analysed straight away.

## How good is it?

Scores are measured on held-out rows and compared with the keyword rules the model replaces (the regex list from my personal-finance app, ported one-to-one in `BaselineRules.cs`).

| Test set | Model accuracy | Keyword rules | Model macro-F1 | Rules macro-F1 |
|---|---|---|---|---|
| Merchants seen in training (1,944 rows) | **100.0%** | 41.1% | 100.0% | 54.3% |
| Merchants never seen in training (3,600 rows) | **61.6%** | 44.7% | 61.2% | 57.0% |

The model returns "Uncategorised" when its confidence is under 50%. On never-seen merchants it then answers 54.5% of rows, and 88.9% of those answers are right.

Read these numbers with three things in mind:

- **The training data is synthetic.** There is no public labelled set of Indian bank narrations, and real statements cannot go in a public repository. `SyntheticData.cs` generates narrations in the formats banks print (UPI, POS, NEFT, ACH, NACH), with the damage banks do to merchant names: upper-casing, truncation, squeezed-out spaces.
- **The 100% is the easy case.** Any model learns merchants it has already seen. The useful number is the second row, where every merchant in the test set was kept out of training. A plain random split would have leaked every merchant into both sides.
- **The amount is not a feature, on purpose.** Using it scored about 3 points higher on unseen merchants, but a restaurant bill of ₹9,800 then fell under the confidence threshold and was never checked for being unusual. A regression test (`The_size_of_a_spend_does_not_change_its_category`) pins this.

`dotnet test` trains the model and fails the build if it drops below the quality gate or stops beating the keyword rules.

## How it works

```mermaid
flowchart LR
    G[Synthetic narration generator] --> T[Training console]
    T -->|model.zip + metrics.json| A[ASP.NET Core API]
    U[React page] -->|CSV| A
    A --> C[Categoriser<br/>text features + SDCA]
    A --> D[Unusual spends<br/>IID spike detector]
    A --> F[Forecast<br/>SSA]
```

| Project | What is in it |
|---|---|
| `src/SpendIntel.Core` | Data generator, CSV reader, baseline rules, ML pipeline, anomaly detector, forecaster |
| `src/SpendIntel.Training` | Console app: trains, evaluates, writes `model.zip` and `metrics.json` |
| `src/SpendIntel.Api` | Minimal API; serves the model and the built UI |
| `web` | React + Vite + TypeScript UI, built into the API's `wwwroot` |
| `tests/SpendIntel.Tests` | Unit tests, API tests, model quality gate |

Training picks between two trainers (SDCA and L-BFGS maximum entropy) on validation merchants, scores the winner once on the two test sets, then refits it on every row for the model that ships. Training is single-threaded and seeded, so the same commit gives the same scores.

## Run it

Needs the .NET 10 SDK and Node 24.

```bash
dotnet run --project src/SpendIntel.Training      # writes src/SpendIntel.Api/model/
(cd web && npm ci && npm run build)               # writes src/SpendIntel.Api/wwwroot/
dotnet run --project src/SpendIntel.Api           # http://localhost:5080/?sample
dotnet test
```

**Where the forecast runs:** ML.NET's SSA forecaster calls Intel MKL, which in turn needs Intel's OpenMP runtime. The NuGet package ships both for Windows x64 only. On Linux x64 it works once `libiomp5` is installed; on Apple Silicon and other ARM machines it cannot run. Where it cannot run, everything else still works, the page says the forecast is unavailable, and the forecasting tests are reported as skipped. CI and the hosted app run on Windows x64.

## API

| Endpoint | Body | Returns |
|---|---|---|
| `POST /api/analyse` | CSV (`text/csv`): `date,narration,amount,type` | Categories, summary, unusual spends, daily series, forecast |
| `POST /api/categorise` | `{ "transactions": [{ "narration", "amount", "type" }] }` | Category and confidence per row |
| `POST /api/anomalies` | Transactions with `date` (and optionally `category`) | Unusual spends |
| `POST /api/forecast` | Transactions with `date`, optional `horizonDays` (1 to 31) | Daily forecast with bounds; 422 under 60 days of history |
| `GET /api/sample` | | A generated six-month statement as CSV |
| `GET /api/model-info` | | The training report (`metrics.json`) |
| `GET /health` | | Liveness and model version |

Errors are RFC 7807 problem details; CSV errors name the line.

## Limits and privacy

- Uploads are analysed in memory for the length of one request. Nothing is stored or logged.
- 1 MB and 5,000 rows per request, 30 requests a minute per client; all three are configuration (`Limits` section).
- This is a demonstration. The model has never seen real customer data, so do not rely on its output for real money decisions.
