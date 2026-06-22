from __future__ import annotations

from pathlib import Path

import pandas as pd

OVERALL_RANK_COLUMNS = [
    "postcode_district",
    "annual_total_crimes",
    "population",
    "annual_crimes_per_1000_population",
    "avg_monthly_crimes_per_1000_population",
    "overall_rank",
    "post_town",
    "coverage_area",
]


def write_outputs(
    frames: dict[str, pd.DataFrame],
    errors: pd.DataFrame,
    monthly_counts: pd.DataFrame,
    output_dir: Path,
) -> Path:
    output_dir.mkdir(parents=True, exist_ok=True)
    workbook = output_dir / "overall_rank.xlsx"
    overall_rank = frames["overall_rank"][OVERALL_RANK_COLUMNS].copy()
    with pd.ExcelWriter(workbook, engine="openpyxl") as writer:
        overall_rank.to_excel(writer, sheet_name="Overall Ranking", index=False)
    return workbook
