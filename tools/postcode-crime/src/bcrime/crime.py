from __future__ import annotations

from collections import Counter

import httpx
import pandas as pd
from shapely import STRtree
from shapely.geometry import Point

from bcrime.config import CATEGORY_DISPLAY_NAMES, POLICE_API_BASE
from bcrime.http import HttpClient
from bcrime.postcodes import load_boundaries

COUNT_COLUMNS = ["postcode_district", "month", "category", "category_name", "crime_count",
                 "collection_status", "source"]
ERROR_COLUMNS = ["postcode_district", "month", "error_reason"]


def latest_crime_months(required: int | None = None) -> list[str]:
    with HttpClient() as client:
        dates = client.get_json(f"{POLICE_API_BASE}/crimes-street-dates")
    months = sorted({item["date"] for item in dates if "date" in item}, reverse=True)
    if not months:
        raise RuntimeError("Police.uk returned no available months.")
    if required is not None and (required < 1 or len(months) < required):
        raise ValueError("Requested number of months is outside API availability.")
    return months if required is None else months[:required]


def count_rows(district: str, month: str, counts: Counter, source: str,
               status: str = "success", categories: set | None = None) -> list[dict]:
    categories = set(CATEGORY_DISPLAY_NAMES) if categories is None else categories
    return [{"postcode_district": district, "month": month, "category": category,
             "category_name": CATEGORY_DISPLAY_NAMES.get(category, category),
             "crime_count": int(counts.get(category, 0)), "collection_status": status,
             "source": source}
            for category in sorted(categories | set(counts))]


def query_box(client: HttpClient, bounds: tuple, month: str, depth: int = 0) -> list:
    west, south, east, north = bounds
    poly = f"{south},{west}:{north},{west}:{north},{east}:{south},{east}"
    try:
        crimes = client.get_json(f"{POLICE_API_BASE}/crimes-street/all-crime",
                                 params={"poly": poly, "date": month})
        if not isinstance(crimes, list):
            raise ValueError("Unexpected Police API response.")
        return crimes
    except httpx.HTTPStatusError as exc:
        if exc.response.status_code != 503 or depth >= 6:
            raise
        middle = (west + east) / 2
        left = query_box(client, (west, south, middle, north), month, depth + 1)
        right = query_box(client, (middle, south, east, north), month, depth + 1)
        return ([c for c in left if float(c["location"]["longitude"]) < middle]
                + [c for c in right if float(c["location"]["longitude"]) >= middle])


def collect_crime_counts(postcodes: pd.DataFrame, months: list[str]
                         ) -> tuple[pd.DataFrame, pd.DataFrame]:
    boundaries = load_boundaries()
    districts = sorted(postcodes.postcode_district)
    tree = STRtree([boundaries[d] for d in districts])
    rows, errors = [], []
    with HttpClient() as client:
        for district in postcodes.postcode_district:
            geometry = boundaries[district]
            for month in months:
                try:
                    counts = Counter()
                    for crime in query_box(client, geometry.bounds, month):
                        location = crime["location"]
                        point = Point(float(location["longitude"]), float(location["latitude"]))
                        owners = tree.query(point, predicate="intersects")
                        if len(owners) and districts[min(owners)] == district:
                            counts[crime["category"]] += 1
                    rows.extend(count_rows(district, month, counts, "Police.uk API"))
                except (httpx.HTTPError, ValueError, KeyError, TypeError) as exc:
                    errors.append({"postcode_district": district, "month": month,
                                   "error_reason": str(exc)})
    return pd.DataFrame(rows, columns=COUNT_COLUMNS), pd.DataFrame(errors, columns=ERROR_COLUMNS)
