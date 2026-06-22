from __future__ import annotations

import pandas as pd

from bcrime.config import MIN_MONTHS_FOR_RANKING


def load_population(path: str) -> pd.DataFrame:
    population = pd.read_csv(path, dtype={"postcode_district": str})
    required = {"postcode_district", "population", "population_source"}
    missing = required - set(population.columns)
    if missing:
        raise ValueError(f"Population file missing columns: {', '.join(sorted(missing))}")
    population["postcode_district"] = (
        population["postcode_district"].str.upper().str.replace(" ", "", regex=False)
    )
    population["population"] = pd.to_numeric(population["population"], errors="coerce")
    return population


def analyse(
    postcodes: pd.DataFrame, monthly_counts: pd.DataFrame, population: pd.DataFrame
) -> dict[str, pd.DataFrame]:
    required_postcodes = set(postcodes["postcode_district"])
    available_population = set(population["postcode_district"])
    missing_population = sorted(required_postcodes - available_population)
    if missing_population:
        raise ValueError(
            "Population missing for postcode districts: " + ", ".join(missing_population)
        )
    population = population[population["postcode_district"].isin(required_postcodes)].copy()
    invalid_population = population[
        population["population"].isna() | (population["population"] <= 0)
    ]
    if not invalid_population.empty:
        districts = ", ".join(invalid_population["postcode_district"].astype(str).head(10))
        message = "Population must be a positive number for every included district."
        raise ValueError(f"{message} Invalid: {districts}")

    successful_months = (
        monthly_counts[["postcode_district", "month"]]
        .drop_duplicates()
        .groupby("postcode_district")
        .size()
        .rename("months_used")
        .reset_index()
    )

    category_totals = (
        monthly_counts.groupby(["postcode_district", "category", "category_name"], as_index=False)[
            "crime_count"
        ]
        .sum()
        .rename(columns={"crime_count": "observed_crimes"})
    )
    category_totals = category_totals.merge(successful_months, on="postcode_district", how="left")
    category_totals = category_totals[
        category_totals["months_used"] >= MIN_MONTHS_FOR_RANKING
    ].copy()
    category_totals["annual_crimes"] = (
        category_totals["observed_crimes"] / category_totals["months_used"] * 12
    )
    category_totals = category_totals.merge(population, on="postcode_district", how="left")
    category_totals["annual_crimes_per_1000_population"] = (
        category_totals["annual_crimes"] / category_totals["population"] * 1000
    )
    category_totals["avg_monthly_crimes_per_1000_population"] = (
        category_totals["annual_crimes_per_1000_population"] / 12
    )
    category_totals["category_rank"] = category_totals.groupby("category")[
        "annual_crimes_per_1000_population"
    ].rank(method="min")

    overall = category_totals.groupby("postcode_district", as_index=False).agg(
        annual_total_crimes=("annual_crimes", "sum"),
        months_used=("months_used", "max"),
        population=("population", "first"),
        population_source=("population_source", "first"),
    )
    overall["annual_crimes_per_1000_population"] = (
        overall["annual_total_crimes"] / overall["population"] * 1000
    )
    overall["avg_monthly_crimes_per_1000_population"] = (
        overall["annual_crimes_per_1000_population"] / 12
    )
    overall["overall_rank"] = overall["annual_crimes_per_1000_population"].rank(method="min")
    overall = overall.merge(postcodes, on="postcode_district", how="left")

    category_wide = category_totals.pivot_table(
        index="postcode_district",
        columns="category",
        values=["annual_crimes", "annual_crimes_per_1000_population"],
        aggfunc="first",
    )
    category_wide.columns = [f"{metric}_{category}" for metric, category in category_wide.columns]
    category_wide = category_wide.reset_index()

    summary = overall.merge(category_wide, on="postcode_district", how="left")
    summary = summary.sort_values("overall_rank").reset_index(drop=True)
    overall = summary.copy()
    category_ranks = category_totals.merge(
        postcodes[["postcode_district", "post_town", "coverage_area"]],
        on="postcode_district",
        how="left",
    ).sort_values(["category", "category_rank", "postcode_district"])

    return {
        "postcode_summary": summary,
        "overall_rank": overall,
        "category_ranks": category_ranks,
    }
