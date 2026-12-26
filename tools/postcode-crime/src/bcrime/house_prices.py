from __future__ import annotations

from datetime import UTC, datetime

import httpx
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
    compact = str(postcode).strip().upper().replace(" ", "")
    return compact[:-3] if len(compact) >= 5 else None


def _ppd_year_url(year: int) -> str:
    return f"{LAND_REGISTRY_PPD_BASE}/pp-{year}.csv"


def load_sales(postcodes: pd.DataFrame, *, start_year: int = 1995,
               latest_year: int | None = None, progress=print) -> pd.DataFrame:
    from bcrime.config import RAW
    from bcrime.downloads import download

    latest_year = latest_year or datetime.now(UTC).year
    if not 1995 <= start_year <= latest_year:
        raise ValueError("House price start year must be between 1995 and the latest year.")
    districts = set(postcodes.postcode_district)
    chunks = []
    for year in range(start_year, latest_year + 1):
        progress(f"Land Registry: {year}")
        try:
            path = download(_ppd_year_url(year), RAW / "prices" / f"pp-{year}.csv",
                            refresh=year >= datetime.now(UTC).year - 1)
        except httpx.HTTPStatusError as exc:
            if year != datetime.now(UTC).year or exc.response.status_code != 404:
                raise
            progress(f"Land Registry: {year} file not yet published; using earlier available years")
            continue
        for chunk in pd.read_csv(path, header=None, names=PPD_COLUMNS,
                                 dtype=str, chunksize=100_000, keep_default_na=False):
            chunk["postcode_district"] = chunk.postcode.map(_postcode_district)
            chunk = chunk[chunk.postcode_district.isin(districts)]
            if not chunk.empty:
                chunks.append(chunk)
    if not chunks:
        return pd.DataFrame(columns=[*PPD_COLUMNS, "postcode_district"])
    sales = pd.concat(chunks, ignore_index=True)
    sales = sales.drop_duplicates("transaction_id", keep="last")
    sales["price"] = pd.to_numeric(sales.price, errors="coerce")
    sales["transfer_date"] = pd.to_datetime(sales.transfer_date, errors="coerce")
    sales = sales[(sales.record_status != "D") & (sales.ppd_category == "A")
                  & sales.property_type.isin(["D", "S", "T", "F"])
                  & (sales.price > 0) & sales.transfer_date.notna()].copy()
    return sales


def aggregate_prices(sales: pd.DataFrame, keys: list[str]) -> pd.DataFrame:
    grouped = sales.groupby(keys, as_index=False).agg(
        average_house_price=("price", "mean"), median_house_price=("price", "median"),
        house_sales_count=("price", "size"),
        house_price_period_start=("transfer_date", "min"),
        house_price_period_end=("transfer_date", "max"))
    for column in ["average_house_price", "median_house_price"]:
        grouped[column] = grouped[column].round(0).astype("Int64")
    for column in ["house_price_period_start", "house_price_period_end"]:
        grouped[column] = pd.to_datetime(grouped[column]).dt.strftime("%Y-%m-%d")
    return grouped


def price_tables(sales: pd.DataFrame, *, months: int = HOUSE_PRICE_MONTHS
                 ) -> tuple[pd.DataFrame, pd.DataFrame]:
    if months <= 0:
        raise ValueError("House price months must be positive.")
    sales = sales.copy()
    sales["transfer_date"] = pd.to_datetime(sales.transfer_date)
    sales["year"] = sales.transfer_date.dt.year
    history_parts = []
    for build in ["All", "Y", "N"]:
        for kind in ["All", "D", "S", "T", "F"]:
            subset = sales if build == "All" else sales[sales.new_build == build]
            subset = subset if kind == "All" else subset[subset.property_type == kind]
            grouped = aggregate_prices(subset, ["postcode_district", "year"])
            grouped["new_build"] = build
            grouped["property_type"] = kind
            history_parts.append(grouped)
    history = pd.concat(history_parts, ignore_index=True)
    latest_date = sales.transfer_date.max()
    recent = sales[sales.transfer_date > latest_date - pd.DateOffset(months=months)]
    summary = aggregate_prices(recent, ["postcode_district"])
    new_build = aggregate_prices(recent[recent.new_build == "Y"], ["postcode_district"])
    new_build = new_build.rename(columns={c: "new_build_" + c for c in new_build
                                         if c != "postcode_district"})
    summary = summary.merge(new_build, on="postcode_district", how="left")
    summary["new_build_house_sales_count"] = summary.new_build_house_sales_count.fillna(0)
    summary["comparison_period_end"] = str(latest_date.date()) if pd.notna(latest_date) else ""
    summary["comparison_months"] = months
    return summary, history


def collect_house_prices(postcodes: pd.DataFrame, *, months: int = HOUSE_PRICE_MONTHS,
                         latest_year: int | None = None, start_year: int = 1995) -> pd.DataFrame:
    from bcrime.config import HOUSE_HISTORY_CSV

    sales = load_sales(postcodes, start_year=start_year, latest_year=latest_year)
    summary, history = price_tables(sales, months=months)
    HOUSE_HISTORY_CSV.parent.mkdir(parents=True, exist_ok=True)
    history.to_csv(HOUSE_HISTORY_CSV, index=False)
    return summary
