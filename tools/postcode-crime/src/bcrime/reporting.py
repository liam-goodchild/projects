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
    workbook = output_dir / "overall_rank.xlsx"
    with pd.ExcelWriter(workbook, engine="openpyxl") as writer:
        frames["overall_rank"].to_excel(writer, sheet_name="Overall Ranking", index=False)
    return workbook
