from __future__ import annotations

from datetime import UTC, datetime

import httpx
import pandas as pd
import pytest

from bcrime.house_prices import PPD_COLUMNS, _postcode_district, load_sales, price_tables


def test_prices_preserve_history_and_compute_actual_new_build_medians() -> None:
    sales = pd.DataFrame([
        ["B13", 100000, "2026-04-01", "Y", "D"],
        ["B13", 200000, "2026-03-01", "Y", "D"],
        ["B13", 900000, "2026-03-02", "N", "F"],
        ["B13", 999999, "1995-01-01", "N", "D"],
        ["WS1", 300000, "2026-01-01", "N", "D"],
    ], columns=["postcode_district", "price", "transfer_date", "new_build", "property_type"])
    summary, history = price_tables(sales)
    b13 = summary.set_index("postcode_district").loc["B13"]
    assert b13.average_house_price == 400000
    assert b13.median_house_price == 200000
    assert b13.new_build_average_house_price == 150000
    assert b13.new_build_median_house_price == 150000
    assert b13.new_build_house_sales_count == 2
    assert 1995 in set(history.year)
    all_sales = history[(history.year == 2026) & (history.new_build == "All")
                        & (history.property_type == "All")].set_index("postcode_district")
    assert all_sales.loc["B13", "median_house_price"] == 200000
    ws1 = summary.set_index("postcode_district").loc["WS1"]
    assert ws1.new_build_house_sales_count == 0
    assert pd.isna(ws1.new_build_average_house_price)


def test_load_sales_excludes_deleted_additional_and_nonresidential_and_deduplicates(
    monkeypatch, tmp_path
) -> None:
    rows = []
    for identifier, price, category, status, kind in [
        ("one", 100, "A", "A", "D"), ("one", 200, "A", "C", "D"),
        ("two", 300, "A", "D", "D"), ("three", 400, "B", "A", "D"),
        ("four", 500, "A", "A", "O"),
    ]:
        row = dict.fromkeys(PPD_COLUMNS, "")
        row.update(transaction_id=identifier, price=price, ppd_category=category,
                   record_status=status, property_type=kind, transfer_date="2026-01-01",
                   postcode="WS1 1AA", new_build="Y")
        rows.append(row)
    path = tmp_path / "prices.csv"
    pd.DataFrame(rows).to_csv(path, index=False, header=False)
    monkeypatch.setattr("bcrime.downloads.download", lambda *args, **kwargs: path)
    sales = load_sales(pd.DataFrame({"postcode_district": ["WS1"]}),
                       start_year=2026, latest_year=2026)
    assert sales.price.tolist() == [200]


def test_postcode_parsing_handles_empty_and_unspaced_postcodes() -> None:
    assert _postcode_district("") is None
    assert _postcode_district(" ws11aa ") == "WS1"
    assert _postcode_district("B13 8AB") == "B13"


def test_empty_prices_do_not_invent_zero_values() -> None:
    summary, history = price_tables(pd.DataFrame(
        columns=[*PPD_COLUMNS, "postcode_district"]))
    assert summary.empty
    assert history.empty


def test_unpublished_current_year_is_allowed_but_missing_history_fails(monkeypatch) -> None:
    def missing(url, *args, **kwargs):
        response = httpx.Response(404, request=httpx.Request("GET", url))
        raise httpx.HTTPStatusError("Not found", request=response.request, response=response)

    monkeypatch.setattr("bcrime.downloads.download", missing)
    current = datetime.now(UTC).year
    districts = pd.DataFrame({"postcode_district": ["B1"]})
    assert load_sales(districts, start_year=current, latest_year=current).empty
    with pytest.raises(httpx.HTTPStatusError):
        load_sales(districts, start_year=current - 1, latest_year=current - 1)
