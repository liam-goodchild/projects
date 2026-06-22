from __future__ import annotations

from datetime import UTC, datetime

import pandas as pd

from bcrime.config import HOUSE_PRICE_MONTHS, LAND_REGISTRY_PPD_BASE

PPD_COLUMNS = [
    "transaction_id",
    "price",
    "transfer_date",
    "postcode",
    "property_type",
    "new_build",
    "tenure",
    "paon",
    "saon",
    "street",
    "locality",
    "town_city",
    "district",
    "county",
    "ppd_category",
    "record_status",
]


def _postcode_district(postcode: object) -> str | None:
    if pd.isna(postcode):
        return None
    outward = str(postcode).strip().upper().split()[0]
    return outward or None


def _ppd_year_url(year: int) -> str:
    return f"{LAND_REGISTRY_PPD_BASE}/pp-{year}.csv"


def collect_house_prices(
    postcodes: pd.DataFrame,
    *,
    months: int = HOUSE_PRICE_MONTHS,
    latest_year: int | None = None,
) -> pd.DataFrame:
    """Aggregate Land Registry sold prices for active postcode districts.

    Reads the current year and two previous years, then keeps the latest `months`
    available based on the maximum transfer date found in those files.
    """
    districts = set(postcodes["postcode_district"].str.upper().str.replace(" ", "", regex=False))
    if latest_year is None:
        latest_year = datetime.now(UTC).year
    years = range(latest_year - 2, latest_year + 1)

    chunks: list[pd.DataFrame] = []
    usecols = [1, 2, 3]
    for year in years:
        url = _ppd_year_url(year)
        for chunk in pd.read_csv(
            url,
            header=None,
            names=PPD_COLUMNS,
            usecols=usecols,
            dtype={"price": "Int64", "postcode": "string"},
            parse_dates=["transfer_date"],
            chunksize=100_000,
        ):
            chunk["postcode_district"] = chunk["postcode"].map(_postcode_district)
            chunk = chunk[chunk["postcode_district"].isin(districts)]
            if not chunk.empty:
                chunks.append(chunk[["postcode_district", "price", "transfer_date"]])

    if not chunks:
        return pd.DataFrame(
            columns=[
                "postcode_district",
                "average_house_price",
                "median_house_price",
                "house_sales_count",
                "house_price_period_start",
                "house_price_period_end",
            ]
        )

    sales = pd.concat(chunks, ignore_index=True)
    latest_date = sales["transfer_date"].max()
    cutoff = latest_date - pd.DateOffset(months=months)
    sales = sales[sales["transfer_date"] > cutoff].copy()

    grouped = sales.groupby("postcode_district", as_index=False).agg(
        average_house_price=("price", "mean"),
        median_house_price=("price", "median"),
        house_sales_count=("price", "size"),
        house_price_period_start=("transfer_date", "min"),
        house_price_period_end=("transfer_date", "max"),
    )
    grouped["average_house_price"] = grouped["average_house_price"].round(0).astype("Int64")
    grouped["median_house_price"] = grouped["median_house_price"].round(0).astype("Int64")
    grouped["house_price_period_start"] = grouped["house_price_period_start"].dt.date.astype(str)
    grouped["house_price_period_end"] = grouped["house_price_period_end"].dt.date.astype(str)
    return grouped.sort_values("postcode_district").reset_index(drop=True)
