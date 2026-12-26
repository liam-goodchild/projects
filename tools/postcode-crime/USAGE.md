# Running the area explorer

Use Python 3.12 or newer. From this repository in PowerShell:

```powershell
python -m venv .venv
.venv/Scripts/python -m pip install -e ".[dev]"
.venv/Scripts/bcrime run
Start-Process outputs/area_report.html
```

The first run downloads several gigabytes of national sold-price data and regional police records. Allow substantial time and disk space. Downloaded sources remain in `data/raw`; reruns reuse them. Recent house-price files are refreshed to incorporate late registrations. The tool runs locally without a server, database or account. The HTML contains its own data, scripts and styles, so sorting and filtering work offline.

## Individual stages

```powershell
.venv/Scripts/bcrime refresh-postcodes
.venv/Scripts/bcrime refresh-population
.venv/Scripts/bcrime collect-crime
.venv/Scripts/bcrime refresh-house-prices
.venv/Scripts/bcrime refresh-schools
.venv/Scripts/bcrime report
```

`report` rebuilds the HTML and CSVs from collected files without network access. `analyse` writes only crime analysis CSVs. Crime and population are required; an uncollected optional source is clearly labelled in the report. After changing the district list, refresh population and all other sources before producing a new report.

To try a shorter collection first:

```powershell
.venv/Scripts/bcrime collect-crime --start 2025-01 --end 2025-12
.venv/Scripts/bcrime refresh-house-prices --start-year 2024
.venv/Scripts/bcrime refresh-schools
.venv/Scripts/bcrime report
```

These commands replace the processed results for that source with the requested period. Cached raw downloads remain available for the next full run. `collect-crime --source api` instead uses every month currently listed by the Police.uk API; it cannot retrieve archive-only history. Failed collections stop the command or appear in the coverage notes; do not interpret missing records as a zero rate.

## School searches for a prospective property

```powershell
.venv/Scripts/bcrime refresh-schools --property-postcode "B13 8AB" --radius-miles 3
.venv/Scripts/bcrime report
```

Replace the example with the full postcode of a home you are considering. This adds a property-postcode search alongside district-centre searches, including schools across district borders. `run --property-postcode "B13 8AB"` also accepts it. A new development may not yet have a recognised postcode; in that case the lookup fails and the existing school output is retained. This is proximity research, not a catchment or admissions guarantee.

The default school radius is three straight-line miles. Primary, secondary, middle and all-through schools are included, with official DfE links, ages and admissions fields. A manually downloaded GIAS establishment CSV can be used with `refresh-schools --source path/to/establishments.csv`. The source snapshot date appears in the school table.

## Geography, history and interpretation

- **Area selection:** all GB district boundary files are searched, irrespective of the starting letters. A district qualifies if its polygon centroid is within 30 straight-line miles of Birmingham Council House (52.4797, −1.9027). Whole districts are analysed, including portions outside the circle. Smaller searches are available with `refresh-postcodes --radius-miles 20`; the supported maximum is 30 miles. This is not a road-distance filter.
- **Boundaries:** community-maintained Wikipedia polygons are an approximation, not an official current postcode boundary product. The selected GeoJSON is saved with the inputs. Differences from Census geography, historic boundaries and newly built areas limit precision. All available polygons are considered; districts missing from the upstream boundary source cannot be discovered.
- **Crime:** the default collector discovers dated Police.uk archives and chooses non-overlapping month windows back to the earliest published street-level data (December 2010 at implementation). It reads regional CSV members using HTTP range requests rather than whole ZIP downloads. Regional forces cover the search region and adjoining counties, plus British Transport Police. For each district, the collector identifies forces that contributed mapped incidents anywhere in the collected period. A month missing any such force file is marked partial for that district. This deliberately conservative check is not proof that every force submitted all its incidents; a short date-restricted collection may not identify every relevant force.
- **Rates:** observed crimes and ASB / Census 2021 residents Ã— 1,000 Ã— 12 / successfully collected months. The recent rate requires a complete common latest 12-month window; historical and annual estimates expose their month counts. The denominator is fixed at 2021, not reconstructed for each year. Changing population, tourism, retail centres, reporting practices and category definitions affect comparison. Unlocated records are excluded and counted in the coverage notes. Boundary points are assigned once by the archive collector; anonymous ASB incidents without unique IDs are preserved. Repeated non-empty crime IDs are flagged; published rows are retained because the associated locations can differ.
- **House prices:** standard category A residential sales from 1995 onwards, grouped by transfer year, new-build flag and property type. Means and medians use individual transactions. Duplicate transaction IDs are removed; deletion records, category B and property type O are excluded. The overview uses a common 24-month window ending at the newest selected-area sale, with dates and sample sizes. Historical nominal prices are not a current valuation or an inflation-adjusted index. New-build sales are evidence of past activity, not current availability.
- **Refreshes:** police archive snapshots are immutable cache entries. Older price files are cached; to incorporate revisions to older years, remove the relevant `data/raw/prices/pp-YYYY.csv` and rerun prices. The latest two calendar years refresh automatically. To update the community boundary source, remove `data/raw/postcode-boundaries.zip` and refresh postcodes and dependent data.

The HTML contains linked source methodology and attribution, including Police.uk (OGL v3.0), Nomis Census 2021, DfE GIAS (OGL v3.0), and Wikipedia contributors' boundary data (CC BY-SA 3.0). Contains HM Land Registry data © Crown copyright and database right 2021. This data is licensed under the Open Government Licence v3.0.

## Outputs and checks

Open `outputs/area_report.html`. Tabs provide the district overview, annual crime, annual prices, categories, nearby schools and coverage notes. Select a district, use the table search, sort column headings, or filter prices by year, new-build status and property type. No combined score is calculated. Supporting CSV files and raw monthly category counts are written to `outputs/`.

```powershell
.venv/Scripts/python -m pytest -q
.venv/Scripts/ruff check src tests
```

The old B-only input and old Excel reports are not used by the new pipeline. Legacy one-mile crime files are rejected: recollect them before reporting. No hosting or Kubernetes deployment is required.
