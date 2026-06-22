from __future__ import annotations

import pandas as pd

from bcrime.house_prices import collect_house_prices


def test_collect_house_prices_aggregates_latest_24_months(monkeypatch) -> None:
    postcodes = pd.DataFrame([{"postcode_district": "B13"}, {"postcode_district": "B28"}])
    sales = pd.DataFrame(
        [
            [100000, "2026-04-01", "B13 8AB"],
            [200000, "2026-03-01", "B13 9CD"],
            [999999, "2023-01-01", "B13 1AA"],
            [300000, "2026-01-01", "B28 0AA"],
            [400000, "2026-02-01", "ZZ1 1ZZ"],
        ],
        columns=["price", "transfer_date", "postcode"],
    )
    sales["transfer_date"] = pd.to_datetime(sales["transfer_date"])

    def fake_read_csv(url, *_args, **_kwargs):
        if "pp-2026.csv" in url:
            yield sales.copy()
        else:
            yield sales.iloc[0:0].copy()

    monkeypatch.setattr(pd, "read_csv", fake_read_csv)

    result = collect_house_prices(postcodes, latest_year=2026)

    b13 = result[result["postcode_district"] == "B13"].iloc[0]
    assert b13["average_house_price"] == 150000
    assert b13["median_house_price"] == 150000
    assert b13["house_sales_count"] == 2
    assert set(result["postcode_district"]) == {"B13", "B28"}
