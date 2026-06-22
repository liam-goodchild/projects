from __future__ import annotations

from pathlib import Path

import pandas as pd


def write_outputs(
    frames: dict[str, pd.DataFrame],
    errors: pd.DataFrame,
    monthly_counts: pd.DataFrame,
    output_dir: Path,
) -> Path:
    output_dir.mkdir(parents=True, exist_ok=True)
    files = {
        "postcode_summary": output_dir / "postcode_summary.csv",
        "overall_rank": output_dir / "overall_rank.csv",
        "category_ranks": output_dir / "category_ranks.csv",
    }
    for name, path in files.items():
        frames[name].to_csv(path, index=False)
    errors.to_csv(output_dir / "collection_errors.csv", index=False)
    monthly_counts.to_csv(output_dir / "raw_monthly_counts.csv", index=False)

    workbook = output_dir / "crime_report.xlsx"
    with pd.ExcelWriter(workbook, engine="openpyxl") as writer:
        frames["overall_rank"].to_excel(writer, sheet_name="Overall Ranking", index=False)
        frames["postcode_summary"].to_excel(writer, sheet_name="Postcode Summary", index=False)
        frames["category_ranks"].to_excel(writer, sheet_name="Category Rankings", index=False)
        errors.to_excel(writer, sheet_name="Collection Errors", index=False)
        monthly_counts.to_excel(writer, sheet_name="Raw Monthly Counts", index=False)
    return workbook
