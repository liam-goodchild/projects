from __future__ import annotations

import typer

from bcrime.analysis import analyse, load_population
from bcrime.config import (
    HOUSE_PRICES_CSV,
    MONTHLY_COUNTS_CSV,
    OUTPUTS,
    POPULATION_CSV,
    POSTCODES_CSV,
)
from bcrime.crime import collect_crime_counts, latest_crime_months
from bcrime.house_prices import collect_house_prices
from bcrime.population import population_for_postcodes
from bcrime.postcodes import (
    create_population_template,
    enrich_with_outcode_coordinates,
    fetch_wikipedia_postcodes,
)
from bcrime.reporting import write_outputs

app = typer.Typer(no_args_is_help=True)


@app.command("refresh-postcodes")
def refresh_postcodes() -> None:
    """Fetch B postcode districts from Wikipedia and enrich them with outcode coordinates."""
    POSTCODES_CSV.parent.mkdir(parents=True, exist_ok=True)
    postcodes = fetch_wikipedia_postcodes()
    postcodes = enrich_with_outcode_coordinates(postcodes)
    postcodes.to_csv(POSTCODES_CSV, index=False)
    typer.echo(f"Wrote {len(postcodes)} postcode districts to {POSTCODES_CSV}")


@app.command("refresh-population")
def refresh_population() -> None:
    """Fetch Census 2021 postcode-district population from Nomis."""
    if not POSTCODES_CSV.exists():
        refresh_postcodes()
    import pandas as pd

    postcodes = pd.read_csv(POSTCODES_CSV, dtype={"postcode_district": str})
    population = population_for_postcodes(postcodes)
    population.to_csv(POPULATION_CSV, index=False)
    typer.echo(f"Wrote {len(population)} population rows to {POPULATION_CSV}")


@app.command("refresh-population-template")
def refresh_population_template() -> None:
    """Create data/input/population.csv for manual/current population values."""
    if not POSTCODES_CSV.exists():
        refresh_postcodes()
    import pandas as pd

    postcodes = pd.read_csv(POSTCODES_CSV, dtype={"postcode_district": str})
    template = create_population_template(postcodes)
    template.to_csv(POPULATION_CSV, index=False)
    typer.echo(f"Wrote population template to {POPULATION_CSV}")


@app.command("collect-crime")
def collect_crime() -> None:
    """Collect latest 12 available months of Police.uk street-level crime counts."""
    if not POSTCODES_CSV.exists():
        refresh_postcodes()
    import pandas as pd

    postcodes = pd.read_csv(POSTCODES_CSV, dtype={"postcode_district": str})
    months = latest_crime_months()
    counts, errors = collect_crime_counts(postcodes, months)
    MONTHLY_COUNTS_CSV.parent.mkdir(parents=True, exist_ok=True)
    OUTPUTS.mkdir(parents=True, exist_ok=True)
    counts.to_csv(MONTHLY_COUNTS_CSV, index=False)
    errors.to_csv(OUTPUTS / "collection_errors.csv", index=False)
    typer.echo(
        f"Collected {len(counts)} category/month rows for months {months[-1]} to {months[0]}"
    )
    typer.echo(f"Wrote monthly counts to {MONTHLY_COUNTS_CSV}")
    if not errors.empty:
        typer.echo(f"Wrote {len(errors)} collection errors to {OUTPUTS / 'collection_errors.csv'}")


@app.command("refresh-house-prices")
def refresh_house_prices() -> None:
    """Fetch and aggregate 24 months of Land Registry sold prices by postcode district."""
    if not POSTCODES_CSV.exists():
        refresh_postcodes()
    import pandas as pd

    postcodes = pd.read_csv(POSTCODES_CSV, dtype={"postcode_district": str})
    house_prices = collect_house_prices(postcodes)
    HOUSE_PRICES_CSV.parent.mkdir(parents=True, exist_ok=True)
    house_prices.to_csv(HOUSE_PRICES_CSV, index=False)
    typer.echo(f"Wrote {len(house_prices)} house price rows to {HOUSE_PRICES_CSV}")


@app.command("analyse")
def analyse_command() -> None:
    """Create CSV rankings from collected crime data and population data."""
    import pandas as pd

    if not POPULATION_CSV.exists():
        raise typer.BadParameter(
            f"Missing {POPULATION_CSV}; run refresh-population-template and fill it in."
        )
    if not MONTHLY_COUNTS_CSV.exists():
        raise typer.BadParameter(f"Missing {MONTHLY_COUNTS_CSV}; run collect-crime first.")
    postcodes = pd.read_csv(POSTCODES_CSV, dtype={"postcode_district": str})
    monthly = pd.read_csv(MONTHLY_COUNTS_CSV, dtype={"postcode_district": str})
    population = load_population(str(POPULATION_CSV))
    frames = analyse(postcodes, monthly, population)
    OUTPUTS.mkdir(parents=True, exist_ok=True)
    for name, frame in frames.items():
        frame.to_csv(OUTPUTS / f"{name}.csv", index=False)
    typer.echo(f"Wrote analysis CSV files to {OUTPUTS}")


@app.command("report")
def report() -> None:
    """Create CSV files and the combined Excel workbook."""
    import pandas as pd

    postcodes = pd.read_csv(POSTCODES_CSV, dtype={"postcode_district": str})
    monthly = pd.read_csv(MONTHLY_COUNTS_CSV, dtype={"postcode_district": str})
    population = load_population(str(POPULATION_CSV))
    errors_path = OUTPUTS / "collection_errors.csv"
    error_columns = ["postcode_district", "month", "error_reason"]
    try:
        errors = (
            pd.read_csv(errors_path)
            if errors_path.exists() and errors_path.stat().st_size > 0
            else pd.DataFrame(columns=error_columns)
        )
    except pd.errors.EmptyDataError:
        errors = pd.DataFrame(columns=error_columns)
    frames = analyse(postcodes, monthly, population)
    house_prices = pd.read_csv(HOUSE_PRICES_CSV) if HOUSE_PRICES_CSV.exists() else None
    workbook = write_outputs(frames, errors, monthly, OUTPUTS, house_prices=house_prices)
    typer.echo(f"Wrote report workbook to {workbook}")


@app.command("run")
def run() -> None:
    """Run refresh-postcodes, collect-crime, analyse, and report."""
    refresh_postcodes()
    if not POPULATION_CSV.exists():
        refresh_population()
    collect_crime()
    refresh_house_prices()
    report()
