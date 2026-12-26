from __future__ import annotations

import pandas as pd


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
    if population.postcode_district.duplicated().any():
        raise ValueError("Duplicate population rows.")
    population = population[population.postcode_district.isin(postcodes.postcode_district)]
    missing = set(postcodes.postcode_district) - set(population.postcode_district)
    if missing:
        raise ValueError("Population missing for postcode districts: " + ", ".join(sorted(missing)))
    if population.population.isna().any() or (population.population <= 0).any():
        raise ValueError("Population must be a positive number for every included district.")
    monthly = monthly_counts[
        monthly_counts.postcode_district.isin(postcodes.postcode_district)].copy()
    if monthly.duplicated(["postcode_district", "month", "category"]).any():
        raise ValueError("Duplicate district/month/category crime rows.")
    if (pd.to_numeric(monthly.crime_count, errors="coerce").isna().any()
            or (monthly.crime_count < 0).any()):
        raise ValueError("Crime counts must be non-negative numbers.")
    if "collection_status" in monthly:
        monthly = monthly[monthly.collection_status == "success"].copy()
    monthly["year"] = monthly.month.str[:4]
    totals = monthly.groupby(["postcode_district", "month", "year"], as_index=False).agg(
        observed_crimes=("crime_count", "sum"))
    annual = totals.groupby(["postcode_district", "year"], as_index=False).agg(
        observed_crimes=("observed_crimes", "sum"), months_used=("month", "nunique"),
        crime_period_start=("month", "min"), crime_period_end=("month", "max"))
    annual = annual.merge(population, on="postcode_district", how="left")
    annual["annual_crimes_per_1000_population"] = (
        annual.observed_crimes / annual.months_used * 12 / annual.population * 1000)
    annual["complete_year"] = annual.months_used == 12
    overall = totals.groupby("postcode_district", as_index=False).agg(
        observed_crimes=("observed_crimes", "sum"), months_used=("month", "nunique"),
        crime_period_start=("month", "min"), crime_period_end=("month", "max"))
    summary = postcodes.merge(population, on="postcode_district", how="left").merge(
        overall, on="postcode_district", how="left")
    summary["annual_total_crimes"] = summary.observed_crimes / summary.months_used * 12
    summary["annual_crimes_per_1000_population"] = (
        summary.annual_total_crimes / summary.population * 1000)
    latest = monthly_counts.month.max() if not monthly_counts.empty else None
    if latest:
        cutoff = str(pd.Period(latest, freq="M") - 11)
        recent = totals[totals.month >= cutoff].groupby("postcode_district", as_index=False).agg(
            recent_crimes=("observed_crimes", "sum"), recent_months=("month", "nunique"))
        summary = summary.merge(recent, on="postcode_district", how="left")
        summary["recent_annual_crimes_per_1000_population"] = (
            summary.recent_crimes / summary.population * 1000).where(summary.recent_months == 12)
    else:
        summary["recent_months"] = 0
        summary["recent_annual_crimes_per_1000_population"] = float("nan")
    category = monthly.groupby(
        ["postcode_district", "category", "category_name"], as_index=False).agg(
            observed_crimes=("crime_count", "sum"), category_months=("month", "nunique"))
    category = category.merge(population, on="postcode_district", how="left")
    category["annual_crimes_per_1000_population"] = (
        category.observed_crimes / category.category_months * 12 / category.population * 1000)
    summary["months_used"] = summary.months_used.fillna(0).astype(int)
    summary["recent_months"] = summary.recent_months.fillna(0).astype(int)
    summary = summary.sort_values("postcode_district").reset_index(drop=True)
    return {"postcode_summary": summary, "crime_history": annual, "crime_categories": category}
