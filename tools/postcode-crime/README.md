# B Postcode Crime Analysis

A repeatable Python CLI for collecting Police.uk street-level crime counts for every `B` postcode district and producing CSV/Excel rankings.

## Setup

```powershell
python -m venv .venv
.\.venv\Scripts\python -m pip install -e ".[dev]"
```

## Commands

```powershell
bcrime refresh-postcodes
bcrime refresh-population-template
# Fill data/input/population.csv with postcode_district,population,population_source
bcrime collect-crime
bcrime analyse
bcrime report
```

Or run the full pipeline after population exists:

```powershell
bcrime run
```

## Outputs

- `outputs/postcode_summary.csv`
- `outputs/overall_rank.csv`
- `outputs/category_ranks.csv`
- `outputs/collection_errors.csv`
- `outputs/raw_monthly_counts.csv`
- `outputs/crime_report.xlsx`

The rate-based analysis fails if `data/input/population.csv` is missing or incomplete.
