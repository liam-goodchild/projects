from __future__ import annotations

from pathlib import Path

import pandas as pd
import typer

from bcrime.analysis import analyse, load_population
from bcrime.archive import collect_archive_counts
from bcrime.config import (
    HOUSE_HISTORY_CSV,
    HOUSE_PRICES_CSV,
    MONTHLY_COUNTS_CSV,
    OUTPUTS,
    POPULATION_CSV,
    POSTCODES_CSV,
    SCHOOLS_CSV,
)
from bcrime.crime import collect_crime_counts, latest_crime_months
from bcrime.house_prices import collect_house_prices
from bcrime.population import population_for_postcodes
from bcrime.postcodes import create_population_template, fetch_nearby_postcodes
from bcrime.reporting import write_outputs
from bcrime.schools import fetch_schools, nearby_schools

app = typer.Typer(no_args_is_help=True)


def read_postcodes() -> pd.DataFrame:
    if not POSTCODES_CSV.exists():
        refresh_postcodes()
    return pd.read_csv(POSTCODES_CSV, dtype={"postcode_district": str})


@app.command("refresh-postcodes")
def refresh_postcodes(radius_miles: float = 30) -> None:
    """Discover outward codes whose district centres are within the radius of Birmingham."""
    postcodes = fetch_nearby_postcodes(radius_miles)
    postcodes.to_csv(POSTCODES_CSV, index=False)
    typer.echo(f"Wrote {len(postcodes)} postcode districts to {POSTCODES_CSV}")


@app.command("refresh-population")
def refresh_population() -> None:
    """Fetch Census 2021 postcode-district population from Nomis."""
    population = population_for_postcodes(read_postcodes())
    population.to_csv(POPULATION_CSV, index=False)
    typer.echo(f"Wrote {len(population)} population rows to {POPULATION_CSV}")


@app.command("refresh-population-template")
def refresh_population_template() -> None:
    """Create data/input/population.csv for manual/current population values."""
    create_population_template(read_postcodes()).to_csv(POPULATION_CSV, index=False)
    typer.echo(f"Wrote population template to {POPULATION_CSV}")


def validate_month(value: str | None) -> str | None:
    if value is not None:
        import re

        if not re.fullmatch(r"\d{4}-(0[1-9]|1[0-2])", value):
            raise typer.BadParameter("Months must use YYYY-MM format.")
    return value


@app.command("collect-crime")
def collect_crime(start: str | None = None, end: str | None = None,
                  source: str = "archive") -> None:
    """Collect all available historical street crime; optionally restrict YYYY-MM dates."""
    validate_month(start)
    validate_month(end)
    if start and end and start > end:
        raise typer.BadParameter("Start month must not be after end month.")
    if source not in {"archive", "api"}:
        raise typer.BadParameter("Source must be archive or api.")
    postcodes = read_postcodes()
    if source == "archive":
        counts, errors = collect_archive_counts(
            postcodes, start=start, end=end, progress=typer.echo)
    else:
        months = [m for m in latest_crime_months() if (not start or m >= start)
                  and (not end or m <= end)]
        counts, errors = collect_crime_counts(postcodes, months)
    if counts.empty:
        raise typer.BadParameter("No crime data collected; check dates and source availability.")
    MONTHLY_COUNTS_CSV.parent.mkdir(parents=True, exist_ok=True)
    OUTPUTS.mkdir(parents=True, exist_ok=True)
    counts.to_csv(MONTHLY_COUNTS_CSV, index=False)
    errors.to_csv(OUTPUTS / "collection_errors.csv", index=False)
    typer.echo(f"Wrote {len(counts)} monthly category rows and {len(errors)} coverage notes.")


@app.command("refresh-house-prices")
def refresh_house_prices(start_year: int = 1995) -> None:
    """Collect Land Registry annual history and recent 24-month prices, including new builds."""
    prices = collect_house_prices(read_postcodes(), start_year=start_year)
    HOUSE_PRICES_CSV.parent.mkdir(parents=True, exist_ok=True)
    prices.to_csv(HOUSE_PRICES_CSV, index=False)
    typer.echo(f"Wrote recent prices to {HOUSE_PRICES_CSV}; annual history to {HOUSE_HISTORY_CSV}")


@app.command("refresh-schools")
def refresh_schools(source: Path | None = None, radius_miles: float = 3,
                    property_postcode: str | None = None) -> None:
    """Find nearby open schools from GIAS; optionally add a full property postcode."""
    schools = nearby_schools(read_postcodes(), fetch_schools(source), radius_miles=radius_miles,
                             property_postcode=property_postcode)
    SCHOOLS_CSV.parent.mkdir(parents=True, exist_ok=True)
    schools.to_csv(SCHOOLS_CSV, index=False)
    typer.echo(f"Wrote {len(schools)} school/location matches to {SCHOOLS_CSV}")


def analysis_inputs() -> tuple[dict, pd.DataFrame]:
    if not POPULATION_CSV.exists() or not MONTHLY_COUNTS_CSV.exists():
        raise typer.BadParameter("Run refresh-population and collect-crime first.")
    monthly = pd.read_csv(MONTHLY_COUNTS_CSV)
    if "source" not in monthly:
        raise typer.BadParameter("Legacy one-mile crime counts detected; run collect-crime again.")
    return analyse(read_postcodes(), monthly, load_population(str(POPULATION_CSV))), monthly


@app.command("analyse")
def analyse_command() -> None:
    """Create postcode and historical analysis CSV files without a composite score."""
    frames, _ = analysis_inputs()
    OUTPUTS.mkdir(parents=True, exist_ok=True)
    for name, frame in frames.items():
        frame.to_csv(OUTPUTS / f"{name}.csv", index=False)
    typer.echo(f"Wrote analysis CSV files to {OUTPUTS}")


@app.command("report")
def report() -> None:
    """Create the standalone sortable HTML report and supporting CSV files."""
    frames, monthly = analysis_inputs()
    errors_path = OUTPUTS / "collection_errors.csv"
    errors = (pd.read_csv(errors_path) if errors_path.exists()
              else pd.DataFrame(columns=["postcode_district", "month", "error_reason"]))
    path = write_outputs(frames, errors, monthly, OUTPUTS,
        house_prices=pd.read_csv(HOUSE_PRICES_CSV) if HOUSE_PRICES_CSV.exists() else None,
        house_history=pd.read_csv(HOUSE_HISTORY_CSV) if HOUSE_HISTORY_CSV.exists() else None,
        schools=pd.read_csv(SCHOOLS_CSV) if SCHOOLS_CSV.exists() else None)
    typer.echo(f"Open {path}")


@app.command("run")
def run(property_postcode: str | None = None) -> None:
    """Refresh all sources and build the HTML report. The first historical run can take hours."""
    refresh_postcodes()
    refresh_population()
    collect_crime()
    refresh_house_prices()
    refresh_schools(property_postcode=property_postcode)
    report()
