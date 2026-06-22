from __future__ import annotations

import re
from datetime import UTC, datetime
from io import StringIO

import pandas as pd

from bcrime.config import EXCLUDED_POSTCODE_DISTRICTS, POSTCODES_IO_BASE, WIKIPEDIA_URL
from bcrime.http import HttpClient

POSTCODE_DISTRICT_RE = re.compile(r"\bB\d{1,2}\b", re.IGNORECASE)


def _clean(value: object) -> str:
    if pd.isna(value):
        return ""
    return re.sub(r"\s+", " ", str(value)).strip()


def fetch_wikipedia_postcodes(url: str = WIKIPEDIA_URL) -> pd.DataFrame:
    with HttpClient() as client:
        try:
            html = client.get_text(url)
        except Exception:
            data = client.get_json(
                "https://en.wikipedia.org/w/api.php",
                params={
                    "action": "parse",
                    "page": "B_postcode_area",
                    "prop": "text",
                    "format": "json",
                },
            )
            html = data["parse"]["text"]["*"]
    tables = pd.read_html(StringIO(html))
    rows: list[dict[str, str]] = []
    for table in tables:
        table.columns = [_clean(c).lower().replace(" ", "_") for c in table.columns]
        district_col = next((c for c in table.columns if "postcode" in c and "district" in c), None)
        if district_col is None:
            continue
        for _, row in table.iterrows():
            districts = sorted(set(POSTCODE_DISTRICT_RE.findall(_clean(row.get(district_col, "")))))
            for district in districts:
                rows.append(
                    {
                        "postcode_district": district.upper().replace(" ", ""),
                        "post_town": _clean(row.get("post_town", row.get("post_towns", ""))),
                        "coverage_area": _clean(row.get("coverage", row.get("coverage_area", ""))),
                        "source_url": url,
                        "extracted_at": datetime.now(UTC).isoformat(timespec="seconds"),
                    }
                )
    if not rows:
        raise RuntimeError("No B postcode district table found on Wikipedia page.")
    frame = pd.DataFrame(rows).drop_duplicates(subset=["postcode_district"])
    frame = frame[~frame["postcode_district"].isin(EXCLUDED_POSTCODE_DISTRICTS)].copy()
    frame["sort_number"] = frame["postcode_district"].str.extract(r"B(\d+)").astype(int)
    frame = frame.sort_values("sort_number").drop(columns=["sort_number"]).reset_index(drop=True)
    return frame


def enrich_with_outcode_coordinates(postcodes: pd.DataFrame) -> pd.DataFrame:
    records: list[dict[str, object]] = []
    with HttpClient() as client:
        for row in postcodes.to_dict("records"):
            district = row["postcode_district"]
            try:
                data = client.get_json(f"{POSTCODES_IO_BASE}/outcodes/{district}")
                result = data.get("result") or {}
                latitude = result.get("latitude")
                longitude = result.get("longitude")
                row.update(
                    {
                        "latitude": latitude,
                        "longitude": longitude,
                        "admin_district": "; ".join(result.get("admin_district") or []),
                        "admin_ward": "; ".join(result.get("admin_ward") or []),
                    }
                )
                if latitude is not None and longitude is not None:
                    try:
                        neighbourhood = client.get_json(
                            "https://data.police.uk/api/locate-neighbourhood",
                            params={"q": f"{latitude},{longitude}"},
                        )
                        force = neighbourhood.get("force", "")
                        neighbourhood_id = neighbourhood.get("neighbourhood", "")
                        details = client.get_json(
                            f"https://data.police.uk/api/{force}/{neighbourhood_id}"
                        )
                        row.update(
                            {
                                "police_force": force,
                                "police_neighbourhood_id": neighbourhood_id,
                                "police_area_name": details.get("name", ""),
                                "police_area_population": details.get("population", ""),
                            }
                        )
                    except Exception as exc:  # noqa: BLE001 - keep postcode row usable
                        row.update(
                            {
                                "police_force": "",
                                "police_neighbourhood_id": "",
                                "police_area_name": "",
                                "police_area_population": "",
                                "police_area_lookup_error": str(exc),
                            }
                        )
            except Exception as exc:  # noqa: BLE001 - captured as row-level collection error
                row.update(
                    {
                        "latitude": None,
                        "longitude": None,
                        "admin_district": "",
                        "admin_ward": "",
                        "lookup_error": str(exc),
                    }
                )
            records.append(row)
    return pd.DataFrame(records)


def create_population_template(postcodes: pd.DataFrame) -> pd.DataFrame:
    columns = ["postcode_district", "population", "population_source"]
    return postcodes[["postcode_district"]].assign(population="", population_source="manual")[
        columns
    ]
