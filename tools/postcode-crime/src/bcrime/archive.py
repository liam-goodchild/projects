from __future__ import annotations

import re
from collections import Counter
from io import BytesIO
from pathlib import Path

import numpy as np
import pandas as pd
import requests
import shapely
from bs4 import BeautifulSoup
from remotezip import RemoteZip
from requests.adapters import HTTPAdapter
from urllib3.util.retry import Retry

from bcrime.config import CATEGORY_DISPLAY_NAMES, RAW
from bcrime.crime import COUNT_COLUMNS, ERROR_COLUMNS, count_rows
from bcrime.http import HttpClient
from bcrime.postcodes import load_boundaries

ARCHIVE_URL = "https://data.police.uk/data/archive/"
REGIONAL_FORCES = {"west-midlands", "west-mercia", "warwickshire", "staffordshire",
                   "leicestershire", "derbyshire", "northamptonshire", "gloucestershire",
                   "cheshire", "nottinghamshire", "btp"}
CATEGORY_KEYS = {name.lower(): key for key, name in CATEGORY_DISPLAY_NAMES.items()}


def archive_plan(html: str) -> list[dict]:
    entries = []
    for element in BeautifulSoup(html, "html.parser").select(".download"):
        link = element.select_one('a[href$=".zip"]')
        period = element.select_one(".contained-range")
        if link is None or period is None:
            continue
        dates = re.search(r"from (\w+ \d{4}) to (\w+ \d{4})", period.get_text())
        if dates:
            start, end = [pd.to_datetime(value, format="%b %Y").strftime("%Y-%m")
                          for value in dates.groups()]
            entries.append({"start": start, "end": end,
                            "url": "https://data.police.uk" + link["href"]})
    if not entries:
        raise ValueError("No dated Police.uk archives found.")
    uncovered = {str(m) for m in pd.period_range(min(e["start"] for e in entries),
                                               max(e["end"] for e in entries), freq="M")}
    plan = []
    while uncovered:
        candidates = [e for e in entries if e["start"] <= max(uncovered) <= e["end"]]
        if not candidates:
            raise ValueError("Archive catalogue has uncovered months.")
        entry = min(candidates, key=lambda e: e["end"])
        months = sorted(m for m in uncovered if entry["start"] <= m <= entry["end"])
        if months:
            plan.append({**entry, "months": months})
            uncovered.difference_update(months)
    if uncovered:
        raise ValueError("Archive catalogue has uncovered months: " + ", ".join(sorted(uncovered)))
    return plan


def spatial_counts(frame: pd.DataFrame, districts: list[str], geometries: list
                   ) -> tuple[dict[str, Counter], int]:
    longitude = pd.to_numeric(frame.Longitude, errors="coerce")
    latitude = pd.to_numeric(frame.Latitude, errors="coerce")
    valid = longitude.between(-180, 180) & latitude.between(-90, 90)
    valid &= ~((longitude == 0) & (latitude == 0))
    points = shapely.points(longitude[valid].to_numpy(), latitude[valid].to_numpy())
    pairs = shapely.STRtree(geometries).query(points, predicate="intersects")
    assigned = {}
    for point, geometry in zip(*pairs, strict=True):
        assigned[point] = min(geometry, assigned.get(point, geometry))
    categories = frame.loc[valid, "Crime type"].to_numpy()
    counts = {district: Counter() for district in districts}
    for point, geometry in assigned.items():
        name = str(categories[point])
        counts[districts[geometry]][CATEGORY_KEYS.get(name.lower(), name)] += 1
    return counts, int(np.count_nonzero(~valid))


def collect_archive_counts(postcodes: pd.DataFrame, *, start: str | None = None,
                           end: str | None = None, cache_dir: Path = RAW / "crime",
                           progress=print) -> tuple[pd.DataFrame, pd.DataFrame]:
    with HttpClient() as client:
        plan = archive_plan(client.get_text(ARCHIVE_URL))
    districts = sorted(postcodes.postcode_district)
    boundaries = load_boundaries()
    geometries = [boundaries[d] for d in districts]
    rows, errors = [], []
    district_forces = {d: set() for d in districts}
    month_forces = {}
    failed_months = set()
    session = requests.Session()
    session.mount("https://", HTTPAdapter(max_retries=Retry(
        total=3, backoff_factor=1, status_forcelist=[429, 500, 502, 503, 504])))
    with session:
        for entry in plan:
            months = [m for m in entry["months"] if (not start or m >= start)
                      and (not end or m <= end)]
            if not months:
                continue
            progress(f"Police archive {entry['end']}: {months[0]} to {months[-1]}")
            with RemoteZip(entry["url"], session=session, timeout=120) as archive:
                members = set(archive.namelist())
                for month in months:
                    counts = {d: Counter() for d in districts}
                    categories = set()
                    available, failed = set(), set()
                    for force in sorted(REGIONAL_FORCES):
                        member = f"{month}/{month}-{force}-street.csv"
                        if member not in members:
                            continue
                        path = cache_dir / entry["end"] / Path(member).name
                        try:
                            if not path.exists():
                                data = archive.read(member)
                                pd.read_csv(BytesIO(data), nrows=1)
                                path.parent.mkdir(parents=True, exist_ok=True)
                                temporary = path.with_suffix(".part")
                                temporary.write_bytes(data)
                                temporary.replace(path)
                            frame = pd.read_csv(path, dtype=str, keep_default_na=False)
                            if "Crime ID" in frame:
                                identifiers = frame.loc[frame["Crime ID"] != "", "Crime ID"]
                                repeated = int(identifiers.duplicated().sum())
                                if repeated:
                                    errors.append({"postcode_district": "all", "month": month,
                                                   "error_reason": f"{force}: {repeated} repeated "
                                                   "crime IDs across the force; published rows "
                                                   "retained because locations may differ"})
                            categories.update(CATEGORY_KEYS.get(name.lower(), name)
                                              for name in frame["Crime type"].unique())
                            by_district, unlocated = spatial_counts(frame, districts, geometries)
                            for district in districts:
                                counts[district].update(by_district[district])
                                if by_district[district]:
                                    district_forces[district].add(force)
                            available.add(force)
                            if unlocated:
                                errors.append({"postcode_district": "all", "month": month,
                                               "error_reason": f"{force}: {unlocated} unlocated "
                                               "records across the force; excluded from mapping"})
                        except (OSError, ValueError, KeyError, requests.RequestException) as exc:
                            failed.add(force)
                            errors.append({"postcode_district": "all", "month": month,
                                           "error_reason": f"{force}: {exc}"})
                    month_forces[month] = available
                    if failed:
                        failed_months.add(month)
                        errors.append({"postcode_district": "all", "month": month,
                                       "error_reason": "Failed force files: "
                                       + ", ".join(sorted(failed))})
                    if available:
                        for district in districts:
                            rows.extend(count_rows(district, month, counts[district],
                                                   entry["url"], categories=categories))
                    progress(f"  {month}: {len(available)} force files")
    incomplete = set()
    for district in districts:
        for month, available in month_forces.items():
            missing = district_forces[district] - available
            if missing or not district_forces[district] or month in failed_months:
                incomplete.add((district, month))
                errors.append({"postcode_district": district, "month": month,
                               "error_reason": "Missing historically observed force files: "
                               + (", ".join(sorted(missing)) or "coverage could not be verified")})
    for row in rows:
        if (row["postcode_district"], row["month"]) in incomplete:
            row["collection_status"] = "partial"
    return pd.DataFrame(rows, columns=COUNT_COLUMNS), pd.DataFrame(errors, columns=ERROR_COLUMNS)
