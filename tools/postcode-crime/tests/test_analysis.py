from __future__ import annotations

import pandas as pd
import pytest

from bcrime.analysis import analyse


def test_analyse_normalises_population_and_annualises_partial_year() -> None:
    postcodes = pd.DataFrame(
        [
            {"postcode_district": "B1", "post_town": "BIRMINGHAM", "coverage_area": "Central"},
            {"postcode_district": "B2", "post_town": "BIRMINGHAM", "coverage_area": "Central"},
        ]
    )
    monthly = pd.DataFrame(
        [
            *[
                {
                    "postcode_district": "B1",
                    "month": f"2025-{month:02d}",
                    "category": "burglary",
                    "category_name": "Burglary",
                    "crime_count": 10,
                }
                for month in range(1, 13)
            ],
            *[
                {
                    "postcode_district": "B2",
                    "month": f"2025-{month:02d}",
                    "category": "burglary",
                    "category_name": "Burglary",
                    "crime_count": 5,
                }
                for month in range(1, 11)
            ],
        ]
    )
    population = pd.DataFrame(
        [
            {"postcode_district": "B1", "population": 1000, "population_source": "test"},
            {"postcode_district": "B2", "population": 1000, "population_source": "test"},
        ]
    )

    result = analyse(postcodes, monthly, population)

    overall = result["postcode_summary"]
    b2 = overall.loc[overall["postcode_district"] == "B2"].iloc[0]
    b1 = overall.loc[overall["postcode_district"] == "B1"].iloc[0]
    assert b2["annual_total_crimes"] == 60
    assert b2["annual_crimes_per_1000_population"] == 60
    assert b1["annual_crimes_per_1000_population"] == 120
    assert pd.isna(b2["recent_annual_crimes_per_1000_population"])
    assert b1["recent_annual_crimes_per_1000_population"] == 120


def test_analyse_fails_when_population_missing() -> None:
    postcodes = pd.DataFrame([{"postcode_district": "B1", "post_town": "", "coverage_area": ""}])
    monthly = pd.DataFrame(
        columns=["postcode_district", "month", "category", "category_name", "crime_count"]
    )
    population = pd.DataFrame(columns=["postcode_district", "population", "population_source"])

    with pytest.raises(ValueError, match="Population missing"):
        analyse(postcodes, monthly, population)


def test_missing_category_months_are_zero_filled_by_collector_contract() -> None:
    # This documents the public analysis contract: collected monthly rows already include zeroes
    # for categories absent in a successful month, so analysis must include them in rates.
    postcodes = pd.DataFrame([{"postcode_district": "B1", "post_town": "", "coverage_area": ""}])
    monthly = pd.DataFrame(
        [
            {
                "postcode_district": "B1",
                "month": f"2025-{month:02d}",
                "category": "robbery",
                "category_name": "Robbery",
                "crime_count": 0,
            }
            for month in range(1, 13)
        ]
    )
    population = pd.DataFrame(
        [{"postcode_district": "B1", "population": 1000, "population_source": "test"}]
    )

    result = analyse(postcodes, monthly, population)

    robbery = result["crime_categories"].iloc[0]
    assert robbery["annual_crimes_per_1000_population"] == 0
