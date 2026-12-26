from __future__ import annotations

from io import StringIO

import pandas as pd

from bcrime.http import HttpClient

NOMIS_P004_URL = "https://www.nomisweb.co.uk/output/census/2021/pcdd_p004.csv"
POPULATION_SOURCE = "Nomis Census 2021 P004 postcode district usual residents"


def fetch_nomis_postcode_district_population(url: str = NOMIS_P004_URL) -> pd.DataFrame:
    """Fetch Census 2021 usual resident counts by postcode district from Nomis P004."""
    with HttpClient() as client:
        csv_text = client.get_text(url)
    population = pd.read_csv(StringIO(csv_text), dtype={"Postcode Districts": str})
    required = {"Postcode Districts", "Count"}
    missing = required - set(population.columns)
    if missing:
        raise ValueError(f"Nomis population CSV missing columns: {', '.join(sorted(missing))}")
    population = population.rename(
        columns={"Postcode Districts": "postcode_district", "Count": "population"}
    )
    population["postcode_district"] = (
        population["postcode_district"].str.upper().str.replace(" ", "", regex=False)
    )
    population["population"] = pd.to_numeric(population["population"], errors="coerce")
    population = population.dropna(subset=["postcode_district", "population"])
    population["population"] = population["population"].astype(int)
    population["population_source"] = POPULATION_SOURCE
    return population[["postcode_district", "population", "population_source"]]


def population_for_postcodes(postcodes: pd.DataFrame) -> pd.DataFrame:
    population = fetch_nomis_postcode_district_population()
    wanted = postcodes[["postcode_district"]].copy()
    wanted["postcode_district"] = (
        wanted["postcode_district"].str.upper().str.replace(" ", "", regex=False)
    )
    merged = wanted.merge(population, on="postcode_district", how="left")
    missing = merged["population"].isna()
    merged.loc[missing, "population_source"] = "missing from Nomis Census 2021 P004"
    merged["population"] = merged["population"].astype("Int64")
    return merged
