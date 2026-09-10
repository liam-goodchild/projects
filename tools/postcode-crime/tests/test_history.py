import json
from collections import Counter

import pandas as pd
import pytest
from bs4 import BeautifulSoup
from shapely.geometry import Polygon, box, mapping

from bcrime.analysis import analyse
from bcrime.archive import archive_plan, collect_archive_counts, spatial_counts
from bcrime.crime import count_rows, latest_crime_months
from bcrime.postcodes import distance_miles, select_districts
from bcrime.reporting import write_outputs
from bcrime.schools import FIELDS, fetch_schools, nearby_schools


def test_archive_plan_covers_all_months_without_overlap_or_monthly_snapshots() -> None:
    html = "".join(f'<div class="download"><a href="/data/archive/{end}.zip">Zip</a>'
                   f'<p class="contained-range">Contains data from {first} to {last}</p></div>'
                   for end, first, last in [
                       ("2026-07", "Aug 2023", "Jul 2026"),
                       ("2026-06", "Jul 2023", "Jun 2026"),
                       ("2023-07", "Aug 2020", "Jul 2023"),
                       ("2020-07", "Dec 2010", "Jul 2020")])
    plan = archive_plan(html)
    assert len(plan) == 3
    months = [m for entry in plan for m in entry["months"]]
    assert len(months) == len(set(months)) == 188
    assert min(months) == "2010-12"
    assert max(months) == "2026-07"


def test_api_months_are_sorted_deduplicated_and_not_limited_to_a_year(monkeypatch) -> None:
    months = [str(m) for m in pd.period_range("2023-01", "2026-01", freq="M")]
    monkeypatch.setattr("bcrime.crime.HttpClient.get_json",
                        lambda *a, **k: [{"date": m} for m in months + months])
    assert latest_crime_months() == list(reversed(months))
    assert len(latest_crime_months(12)) == 12


def test_spatial_assignment_excludes_holes_and_preserves_identical_asb_incidents() -> None:
    polygon = Polygon([(0, 0), (2, 0), (2, 2), (0, 2)],
                      [[(.5, .5), (1, .5), (1, 1), (.5, 1)]])
    frame = pd.DataFrame({"Longitude": [.2, .2, .75, 2, 20, ""],
                          "Latitude": [.2, .2, .75, 1, 20, ""],
                          "Crime type": ["Anti-social behaviour"] * 6})
    counts, unlocated = spatial_counts(frame, ["B1", "WS1"], [polygon, box(2, 0, 3, 2)])
    assert sum(sum(c.values()) for c in counts.values()) == 3
    assert counts["B1"]["anti-social-behaviour"] == 3
    assert unlocated == 1


def test_selection_includes_non_b_and_excludes_distant_b() -> None:
    features = [{"properties": {"name": district}, "geometry": mapping(geometry)}
                for district, geometry in [("WS1", box(-1.91, 52.47, -1.90, 52.48)),
                                           ("B99", box(-3, 54, -2.9, 54.1))]]
    frame, boundaries = select_districts(features)
    assert frame.postcode_district.tolist() == ["WS1"]
    assert len(boundaries["features"]) == 1
    assert distance_miles(52, -1, 52, -1) == 0


def test_failed_months_do_not_become_zero_and_uncollected_districts_remain_visible() -> None:
    postcodes = pd.DataFrame({"postcode_district": ["B1", "WS1"]})
    population = postcodes.assign(population=1000, population_source="test")
    rows = []
    for month in range(1, 13):
        rows.extend(count_rows("B1", f"2025-{month:02}", Counter({"burglary": 10}), "test",
                               "partial" if month == 12 else "success"))
    result = analyse(postcodes, pd.DataFrame(rows), population)
    summary = result["postcode_summary"].set_index("postcode_district")
    assert summary.loc["B1", "months_used"] == 11
    assert summary.loc["B1", "annual_crimes_per_1000_population"] == 120
    assert pd.isna(summary.loc["B1", "recent_annual_crimes_per_1000_population"])
    assert summary.loc["WS1", "months_used"] == 0
    assert pd.isna(summary.loc["WS1", "annual_crimes_per_1000_population"])
    assert not result["crime_history"].iloc[0].complete_year


def test_duplicate_monthly_counts_are_rejected() -> None:
    postcodes = pd.DataFrame({"postcode_district": ["B1"]})
    rows = count_rows("B1", "2025-01", Counter(), "test")
    with pytest.raises(ValueError, match="Duplicate"):
        analyse(postcodes, pd.DataFrame(rows + rows),
                postcodes.assign(population=100, population_source="test"))


def test_nearby_schools_cross_district_borders() -> None:
    postcodes = pd.DataFrame({"postcode_district": ["B1"], "latitude": [52.48],
                              "longitude": [-1.90]})
    schools = pd.DataFrame({"urn": [1, 2], "school_latitude": [52.481, 54],
                            "school_longitude": [-1.90, -1.90],
                            "school_postcode": ["B2 1AA", "ZZ1 1ZZ"]})
    nearby = nearby_schools(postcodes, schools, radius_miles=1)
    assert nearby.urn.tolist() == [1]
    assert nearby.iloc[0].search_location == "B1 district centre"


def test_school_source_excludes_closed_and_unmapped_establishments(tmp_path) -> None:
    rows = []
    for urn, status, easting in [(1, "Open", "407000"), (2, "Closed", "407000"),
                                  (3, "Open", "")]:
        row = dict.fromkeys(FIELDS, "")
        row.update({"URN": str(urn), "EstablishmentName": f"School {urn}",
                    "EstablishmentStatus (name)": status, "PhaseOfEducation (name)": "Primary",
                    "Easting": easting, "Northing": "287000"})
        rows.append(row)
    path = tmp_path / "schools.csv"
    pd.DataFrame(rows).to_csv(path, index=False)
    schools = fetch_schools(path)
    assert schools.urn.tolist() == ["1"]
    assert schools.iloc[0].schools_missing_coordinates_nationally == 1
    assert schools.iloc[0].school_latitude == pytest.approx(52.48, abs=.02)


def test_html_is_self_contained_and_escapes_source_content(tmp_path) -> None:
    malicious = '</script><script>alert("unsafe")</script>'
    frames = {"postcode_summary": pd.DataFrame({"postcode_district": ["B1"],
                                               "coverage_area": [malicious]})}
    path = write_outputs(frames, pd.DataFrame(), pd.DataFrame(), tmp_path)
    html = path.read_text(encoding="utf-8")
    assert malicious not in html
    soup = BeautifulSoup(html, "html.parser")
    data = json.loads(soup.select_one("#report-data").string)
    assert data["postcode_summary"][0]["coverage_area"] == malicious
    assert not soup.select("script[src]")
    assert (tmp_path / "postcode_summary.csv").exists()
    assert "\u00a3" in html
    assert "\u00c2" not in html


def test_missing_force_marks_only_affected_district_month_partial(monkeypatch, tmp_path) -> None:
    files = {}
    for month, force, lon in [("2025-01", "west-midlands", .5),
                               ("2025-02", "west-midlands", .5),
                               ("2025-01", "west-mercia", 2.5)]:
        files[f"{month}/{month}-{force}-street.csv"] = (
            f"Longitude,Latitude,Crime type\n{lon},0.5,Burglary\n").encode()

    class FakeArchive:
        def __init__(self, *args, **kwargs):
            pass

        def __enter__(self):
            return self

        def __exit__(self, *args):
            pass

        def namelist(self):
            return list(files)

        def read(self, name):
            return files[name]

    monkeypatch.setattr("bcrime.archive.RemoteZip", FakeArchive)
    monkeypatch.setattr("bcrime.archive.HttpClient.get_text", lambda *a, **k: "")
    monkeypatch.setattr("bcrime.archive.archive_plan", lambda html: [
        {"months": ["2025-01", "2025-02"], "end": "2025-02", "url": "https://test"}])
    monkeypatch.setattr("bcrime.archive.load_boundaries", lambda: {
        "B1": box(0, 0, 1, 1), "WS1": box(2, 0, 3, 1)})
    counts, errors = collect_archive_counts(pd.DataFrame({"postcode_district": ["B1", "WS1"]}),
                                            cache_dir=tmp_path, progress=lambda _: None)
    assert set(counts.category) == {"burglary"}
    february = counts[counts.month == "2025-02"]
    assert set(february[february.postcode_district == "B1"].collection_status) == {"success"}
    assert set(february[february.postcode_district == "WS1"].collection_status) == {"partial"}
    assert errors.postcode_district.tolist() == ["WS1"]
