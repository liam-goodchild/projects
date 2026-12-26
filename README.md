# projects

Personal projects in one repository.

| Path | What it is | Status |
| --- | --- | --- |
| [`apps/portfolio`](./apps/portfolio) | Portfolio and blog at [skyhaven.ltd](https://skyhaven.ltd) | Live |
| [`apps/goodnews`](./apps/goodnews) | Good News Plastering website at [goodnewsplastering.co.uk](https://goodnewsplastering.co.uk) | Live |
| [`tools/dev-config`](./tools/dev-config) | Developer machine, Claude Code and Codex configuration | In use |
| [`tools/reticle`](./tools/reticle) | Windows screenshot and screen recording tool | In use |
| [`tools/postcode-crime`](./tools/postcode-crime) | Home search comparison of postcode districts | In use |
| [`platform/azure`](./platform/azure) | Azure landing zone, applied by hand | In use |
| [`archive/braveart`](./archive/braveart) | Art gallery storefront | Archived |
| [`archive/certwatch`](./archive/certwatch) | Certification expiry tracker | Archived |
| [`archive/powertoggle`](./archive/powertoggle) | Azure VM scheduling from resource tags | Archived |

## Layout

- `apps/`: deployed websites. Each uses `frontend/`, `functions/`, `infra/` and `docs/` where needed.
- `tools/`: things that run locally.
- `platform/`: shared cloud foundations.
- `archive/`: code kept for reference, with no pipelines.

Pull requests run checks only. Merging to `main` deploys the app that changed.
