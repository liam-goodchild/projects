from __future__ import annotations

from datetime import UTC, datetime, timedelta
from pathlib import Path

import httpx
import pandas as pd
from pyproj import Transformer

from bcrime.config import POSTCODES_IO_BASE, RAW
from bcrime.downloads import download
from bcrime.http import HttpClient
from bcrime.postcodes import distance_miles

GIAS_URL = "https://get-information-schools.service.gov.uk/"
FIELDS = {"URN": "urn", "EstablishmentName": "school_name", "Postcode": "school_postcode",
          "PhaseOfEducation (name)": "phase", "TypeOfEstablishment (name)": "school_type",
          "StatutoryLowAge": "age_from", "StatutoryHighAge": "age_to",
          "AdmissionsPolicy (name)": "admissions_policy", "Gender (name)": "gender",
          "ReligiousCharacter (name)": "religious_character"}


def fetch_schools(source: Path | None = None) -> pd.DataFrame:
    if source is None:
        for days in range(7):
            date = datetime.now(UTC).date() - timedelta(days=days)
            url = ("https://ea-edubase-api-prod.azurewebsites.net/edubase/downloads/public/"
                   f"edubasealldata{date:%Y%m%d}.csv")
            try:
                source = download(url, RAW / "schools" / f"gias-{date}.csv")
                break
            except httpx.HTTPStatusError as exc:
                if exc.response.status_code != 404:
                    raise
        if source is None:
            raise ValueError("No GIAS export found in the last seven days; use --source CSV.")
    frame = pd.read_csv(source, encoding="cp1252", dtype=str, keep_default_na=False)
    required = {*FIELDS, "EstablishmentStatus (name)", "Easting", "Northing"}
    if missing := required - set(frame.columns):
        raise ValueError("GIAS export missing columns: " + ", ".join(sorted(missing)))
    frame = frame[frame["EstablishmentStatus (name)"] == "Open"].copy()
    frame = frame[frame["PhaseOfEducation (name)"].isin(
        ["Primary", "Secondary", "All-through", "Middle deemed primary",
         "Middle deemed secondary"])]
    east = pd.to_numeric(frame.Easting, errors="coerce")
    north = pd.to_numeric(frame.Northing, errors="coerce")
    valid = east.between(1, 700000) & north.between(1, 1300000)
    missing_coordinates = int((~valid).sum())
    frame = frame[valid].copy()
    transform = Transformer.from_crs("EPSG:27700", "EPSG:4326", always_xy=True)
    frame["school_longitude"], frame["school_latitude"] = transform.transform(
        east[valid].to_numpy(), north[valid].to_numpy())
    frame = frame.rename(columns=FIELDS)
    frame["details_url"] = GIAS_URL + "Establishments/Establishment/Details/" + frame.urn
    frame["source_file"] = source.name
    frame["schools_missing_coordinates_nationally"] = missing_coordinates
    return frame[[*FIELDS.values(), "school_latitude", "school_longitude", "details_url",
                  "source_file", "schools_missing_coordinates_nationally"]]


def nearby_schools(postcodes: pd.DataFrame, schools: pd.DataFrame, *, radius_miles: float = 3,
                   property_postcode: str | None = None) -> pd.DataFrame:
    if radius_miles <= 0:
        raise ValueError("School radius must be positive.")
    locations = postcodes[["postcode_district", "latitude", "longitude"]].copy()
    locations["search_location"] = locations.postcode_district + " district centre"
    if property_postcode:
        with HttpClient() as client:
            result = client.get_json(f"{POSTCODES_IO_BASE}/postcodes/{property_postcode}")["result"]
        locations = pd.concat([locations, pd.DataFrame([{
            "postcode_district": result["outcode"], "latitude": result["latitude"],
            "longitude": result["longitude"], "search_location": result["postcode"]}])])
    matches = []
    for row in locations.to_dict("records"):
        distances = pd.Series([distance_miles(
            row["latitude"], row["longitude"], lat, lon)
            for lat, lon in zip(schools.school_latitude, schools.school_longitude, strict=True)],
            index=schools.index)
        nearby = schools[distances <= radius_miles].copy()
        nearby["school_distance_miles"] = distances[distances <= radius_miles]
        nearby["postcode_district"] = row["postcode_district"]
        nearby["search_location"] = row["search_location"]
        nearby["school_radius_miles"] = radius_miles
        matches.append(nearby)
    return pd.concat(matches, ignore_index=True).sort_values(
        ["postcode_district", "search_location", "school_distance_miles"])
