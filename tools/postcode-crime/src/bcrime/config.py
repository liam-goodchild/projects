from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DATA_INPUT = ROOT / "data" / "input"
DATA_PROCESSED = ROOT / "data" / "processed"
OUTPUTS = ROOT / "outputs"

POSTCODES_CSV = DATA_INPUT / "postcode_districts.csv"
POPULATION_CSV = DATA_INPUT / "population.csv"
MONTHLY_COUNTS_CSV = DATA_PROCESSED / "monthly_crime_counts.csv"
COLLECTION_ERRORS_CSV = OUTPUTS / "collection_errors.csv"
HOUSE_PRICES_CSV = DATA_PROCESSED / "house_prices.csv"

POLICE_API_BASE = "https://data.police.uk/api"
POSTCODES_IO_BASE = "https://api.postcodes.io"

HTTP_TIMEOUT_SECONDS = 30.0
HTTP_RETRIES = 3

CATEGORY_DISPLAY_NAMES = {
    "anti-social-behaviour": "Anti-social behaviour",
    "bicycle-theft": "Bicycle theft",
    "burglary": "Burglary",
    "criminal-damage-arson": "Criminal damage and arson",
    "drugs": "Drugs",
    "other-crime": "Other crime",
    "other-theft": "Other theft",
    "possession-of-weapons": "Possession of weapons",
    "public-order": "Public order",
    "robbery": "Robbery",
    "shoplifting": "Shoplifting",
    "theft-from-the-person": "Theft from the person",
    "vehicle-crime": "Vehicle crime",
    "violent-crime": "Violence and sexual offences",
}


@dataclass(frozen=True)
class Paths:
    postcodes: Path = POSTCODES_CSV
    population: Path = POPULATION_CSV
    monthly_counts: Path = MONTHLY_COUNTS_CSV
    collection_errors: Path = COLLECTION_ERRORS_CSV
    outputs: Path = OUTPUTS
    processed: Path = DATA_PROCESSED



LAND_REGISTRY_PPD_BASE = (
    "https://price-paid-data.publicdata.landregistry.gov.uk"
)
HOUSE_PRICE_MONTHS = 24

BOUNDARIES_JSON = DATA_INPUT / "district_boundaries.geojson"
SCHOOLS_CSV = DATA_PROCESSED / "schools.csv"
HOUSE_HISTORY_CSV = DATA_PROCESSED / "house_price_history.csv"
RAW = ROOT / "data" / "raw"
BIRMINGHAM_LATITUDE = 52.4797
BIRMINGHAM_LONGITUDE = -1.9027
