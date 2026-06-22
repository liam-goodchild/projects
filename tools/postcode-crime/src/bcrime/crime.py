from __future__ import annotations

from collections import Counter

import pandas as pd

from bcrime.config import CATEGORY_DISPLAY_NAMES, POLICE_API_BASE, REQUIRED_MONTHS
from bcrime.http import HttpClient


def latest_crime_months(required: int = REQUIRED_MONTHS) -> list[str]:
    with HttpClient() as client:
        dates = client.get_json(f"{POLICE_API_BASE}/crimes-street-dates")
    months = [item["date"] for item in dates if "date" in item]
    if len(months) < required:
        raise RuntimeError(
            f"Police.uk returned only {len(months)} available months; need {required}."
        )
    return months[:required]


def collect_crime_counts(
    postcodes: pd.DataFrame, months: list[str]
) -> tuple[pd.DataFrame, pd.DataFrame]:
    count_rows: list[dict[str, object]] = []
    error_rows: list[dict[str, object]] = []
    categories = sorted(CATEGORY_DISPLAY_NAMES)
    with HttpClient() as client:
        for row in postcodes.to_dict("records"):
            district = row["postcode_district"]
            lat = row.get("latitude")
            lng = row.get("longitude")
            if pd.isna(lat) or pd.isna(lng):
                error_rows.append(
                    {
                        "postcode_district": district,
                        "month": "",
                        "error_reason": "Missing latitude/longitude",
                    }
                )
                continue
            for month in months:
                try:
                    crimes = client.get_json(
                        f"{POLICE_API_BASE}/crimes-street/all-crime",
                        params={"lat": lat, "lng": lng, "date": month},
                    )
                    by_category = Counter(str(crime.get("category", "unknown")) for crime in crimes)
                    for category in sorted(set(categories) | set(by_category)):
                        count_rows.append(
                            {
                                "postcode_district": district,
                                "month": month,
                                "category": category,
                                "category_name": CATEGORY_DISPLAY_NAMES.get(category, category),
                                "crime_count": int(by_category.get(category, 0)),
                                "collection_status": "success",
                            }
                        )
                except Exception as exc:  # noqa: BLE001 - recorded for QA report
                    error_rows.append(
                        {"postcode_district": district, "month": month, "error_reason": str(exc)}
                    )
    error_columns = ["postcode_district", "month", "error_reason"]
    return pd.DataFrame(count_rows), pd.DataFrame(error_rows, columns=error_columns)
