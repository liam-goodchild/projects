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
    "post_town": "Post Town",
    "coverage_area": "Coverage Area",
}


def write_outputs(
    frames: dict[str, pd.DataFrame],
    errors: pd.DataFrame,
    monthly_counts: pd.DataFrame,
    output_dir: Path,
) -> Path:
    output_dir.mkdir(parents=True, exist_ok=True)
    workbook = output_dir / "overall_rank.xlsx"
    overall_rank = frames["overall_rank"][list(OVERALL_RANK_COLUMNS)].rename(
        columns=OVERALL_RANK_COLUMNS
    )
    with pd.ExcelWriter(workbook, engine="openpyxl") as writer:
        overall_rank.to_excel(writer, sheet_name="Overall Ranking", index=False)
    return workbook
