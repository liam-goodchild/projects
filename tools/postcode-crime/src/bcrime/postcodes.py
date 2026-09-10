from __future__ import annotations

import json
import math
from zipfile import ZipFile

import pandas as pd
from shapely.geometry import mapping, shape

from bcrime.config import BIRMINGHAM_LATITUDE, BIRMINGHAM_LONGITUDE, BOUNDARIES_JSON, RAW
from bcrime.downloads import download

BOUNDARY_SOURCE = "https://github.com/missinglink/uk-postcode-polygons"
BOUNDARY_DOWNLOAD = "https://codeload.github.com/missinglink/uk-postcode-polygons/zip/refs/heads/master"


def distance_miles(lat: float, lon: float, other_lat: float, other_lon: float) -> float:
    lat, lon, other_lat, other_lon = map(math.radians, (lat, lon, other_lat, other_lon))
    value = (math.sin((other_lat - lat) / 2) ** 2
             + math.cos(lat) * math.cos(other_lat) * math.sin((other_lon - lon) / 2) ** 2)
    return 3958.7613 * 2 * math.asin(min(1, math.sqrt(value)))


def select_districts(features: list[dict], radius_miles: float = 30) -> tuple[pd.DataFrame, dict]:
    if not 0 < radius_miles <= 30:
        raise ValueError("Radius must be greater than zero and at most 30 miles.")
    rows, selected = [], []
    for feature in features:
        district = feature["properties"]["name"].strip().upper()
        geometry = shape(feature["geometry"])
        if geometry.is_empty or geometry.geom_type not in {"Polygon", "MultiPolygon"}:
            continue
        if not geometry.is_valid:
            raise ValueError(f"Invalid postcode boundary: {district}")
        centre = geometry.centroid
        distance = distance_miles(centre.y, centre.x, BIRMINGHAM_LATITUDE, BIRMINGHAM_LONGITUDE)
        if distance > radius_miles:
            continue
        selected.append({"type": "Feature", "properties": {"name": district},
                         "geometry": mapping(geometry)})
        rows.append({"postcode_district": district, "latitude": centre.y,
                     "longitude": centre.x, "distance_miles": distance,
                     "post_town": "", "coverage_area": feature["properties"].get("description", ""),
                     "source_url": BOUNDARY_SOURCE, "search_radius_miles": radius_miles})
    if not rows:
        raise ValueError("No postcode districts found inside the search radius.")
    frame = pd.DataFrame(rows).sort_values("postcode_district").reset_index(drop=True)
    if frame.postcode_district.duplicated().any():
        raise ValueError("Duplicate postcode district boundaries.")
    return frame, {"type": "FeatureCollection", "features": selected}


def fetch_nearby_postcodes(radius_miles: float = 30) -> pd.DataFrame:
    path = download(BOUNDARY_DOWNLOAD, RAW / "postcode-boundaries.zip")
    features = []
    with ZipFile(path) as archive:
        for name in archive.namelist():
            if "/geojson/" in name and name.endswith(".geojson"):
                features.extend(json.loads(archive.read(name))["features"])
    frame, boundaries = select_districts(features, radius_miles)
    BOUNDARIES_JSON.parent.mkdir(parents=True, exist_ok=True)
    BOUNDARIES_JSON.write_text(json.dumps(boundaries), encoding="utf-8")
    return frame


def load_boundaries() -> dict:
    if not BOUNDARIES_JSON.exists():
        raise ValueError("Missing district boundaries; run refresh-postcodes first.")
    data = json.loads(BOUNDARIES_JSON.read_text(encoding="utf-8"))
    return {f["properties"]["name"]: shape(f["geometry"]) for f in data["features"]}


def create_population_template(postcodes: pd.DataFrame) -> pd.DataFrame:
    columns = ["postcode_district", "population", "population_source"]
    return postcodes[["postcode_district"]].assign(population="", population_source="manual")[
        columns
    ]
