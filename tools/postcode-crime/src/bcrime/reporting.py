from __future__ import annotations

from pathlib import Path

import pandas as pd

OVERALL_RANK_COLUMNS = {
    "postcode_district": "Postcode District",
    "annual_total_crimes": "Annual Total Crimes",
    "population": "Population",
    "annual_crimes_per_1000_population": "Annual Crimes per 1,000 Population",
    "avg_monthly_crimes_per_1000_population": "Average Monthly Crimes per 1,000 Population",
    "overall_rank": "Overall Rank",
    "average_house_price": "Average House Price",
    "median_house_price": "Median House Price",
    "house_sales_count": "House Sales Count",
    "house_price_period_start": "House Price Period Start",
    "house_price_period_end": "House Price Period End",
    "post_town": "Post Town",
    "coverage_area": "Coverage Area",
}

HOUSE_PRICE_COLUMNS = [
    "postcode_district",
    "average_house_price",
    "median_house_price",
    "house_sales_count",
    "house_price_period_start",
    "house_price_period_end",
]


def write_outputs(
    frames: dict[str, pd.DataFrame],
    errors: pd.DataFrame,
    monthly_counts: pd.DataFrame,
    output_dir: Path,
    *,
    house_prices: pd.DataFrame | None = None,
) -> Path:
    output_dir.mkdir(parents=True, exist_ok=True)
    workbook = output_dir / "overall_rank.xlsx"
    overall_rank = frames["overall_rank"].copy()
    if house_prices is not None and not house_prices.empty:
        overall_rank = overall_rank.merge(
            house_prices[HOUSE_PRICE_COLUMNS], on="postcode_district", how="left"
        )
    else:
        for column in HOUSE_PRICE_COLUMNS:
            if column != "postcode_district":
                overall_rank[column] = pd.NA
    overall_rank = overall_rank[list(OVERALL_RANK_COLUMNS)].rename(columns=OVERALL_RANK_COLUMNS)
    with pd.ExcelWriter(workbook, engine="openpyxl") as writer:
        overall_rank.to_excel(writer, sheet_name="Overall Ranking", index=False)
    return workbook
