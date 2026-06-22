from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DATA_INPUT = ROOT / "data" / "input"
DATA_PROCESSED = ROOT / "data" / "processed"
OUTPUTS = ROOT / "outputs"

POSTCODES_CSV = DATA_INPUT / "b_postcode_districts.csv"
POPULATION_CSV = DATA_INPUT / "population.csv"
MONTHLY_COUNTS_CSV = DATA_PROCESSED / "monthly_crime_counts.csv"
COLLECTION_ERRORS_CSV = OUTPUTS / "collection_errors.csv"
HOUSE_PRICES_CSV = DATA_PROCESSED / "house_prices.csv"

WIKIPEDIA_URL = "https://en.wikipedia.org/wiki/B_postcode_area"
POLICE_API_BASE = "https://data.police.uk/api"
POSTCODES_IO_BASE = "https://api.postcodes.io"

REQUIRED_MONTHS = 12
MIN_MONTHS_FOR_RANKING = 10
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


EXCLUDED_POSTCODE_DISTRICTS = {"B99"}

LAND_REGISTRY_PPD_BASE = (
    "http://prod.publicdata.landregistry.gov.uk.s3-website-eu-west-1.amazonaws.com"
)
HOUSE_PRICE_MONTHS = 24
