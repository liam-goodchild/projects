from __future__ import annotations

import json
from datetime import UTC, datetime
from pathlib import Path

import pandas as pd


def write_outputs(frames: dict[str, pd.DataFrame], errors: pd.DataFrame,
                  monthly_counts: pd.DataFrame, output_dir: Path, *,
                  house_prices: pd.DataFrame | None = None,
                  house_history: pd.DataFrame | None = None,
                  schools: pd.DataFrame | None = None) -> Path:
    output_dir.mkdir(parents=True, exist_ok=True)
    summary = frames["postcode_summary"].copy()
    if house_prices is not None and not house_prices.empty:
        summary = summary.merge(house_prices, on="postcode_district", how="left")
    if schools is not None:
        centre = schools[schools.search_location.str.endswith(" district centre")]
        for name, phases in [("primary", ["Primary", "All-through",
                                          "Middle deemed primary"]),
                             ("secondary", ["Secondary", "All-through",
                                            "Middle deemed secondary"])]:
            grouped = centre[centre.phase.isin(phases)].groupby("postcode_district").agg(
                **{f"nearby_{name}_schools": ("urn", "nunique"),
                   f"nearest_{name}_miles": ("school_distance_miles", "min")}).reset_index()
            summary = summary.merge(grouped, on="postcode_district", how="left")
            summary[f"nearby_{name}_schools"] = summary[f"nearby_{name}_schools"].fillna(0)
    tables = {**frames, "postcode_summary": summary, "collection_errors": errors,
              "raw_monthly_counts": monthly_counts,
              "house_price_history": house_history if house_history is not None else pd.DataFrame(),
              "schools": schools if schools is not None else pd.DataFrame()}
    for name, frame in tables.items():
        frame.to_csv(output_dir / f"{name}.csv", index=False)
    payload = {name: json.loads(frame.to_json(orient="records")) for name, frame in tables.items()
               if name != "raw_monthly_counts"}
    payload["generated_at"] = datetime.now(UTC).isoformat(timespec="seconds")
    payload["schools_collected"] = schools is not None
    payload["prices_collected"] = house_prices is not None
    payload["crime_start"] = monthly_counts.month.min() if not monthly_counts.empty else None
    payload["crime_end"] = monthly_counts.month.max() if not monthly_counts.empty else None
    serialized = json.dumps(payload, ensure_ascii=True, allow_nan=False).replace("<", "\\u003c")
    template = Path(__file__).with_name("report.html").read_text(encoding="utf-8")
    report = output_dir / "area_report.html"
    report.write_text(template.replace("__REPORT_DATA__", serialized), encoding="utf-8")
    return report
