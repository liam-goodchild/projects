# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

CVEngine is a serverless portfolio site hosted on Azure. Three components:

- **frontend/** - Static HTML/CSS/JS portfolio site (vanilla CSS, no framework, no build step). Space Grotesk + JetBrains Mono fonts, Font Awesome 6.3.0, AOS scroll animations.
- **functions/** - Node.js 18.x Azure Function (`UpdateVisitorCount`, GET/POST) tracking visitors in Cosmos DB. Runtime v2.0. Cosmos connection via `COSMOSDB_CONNECTION_STRING`.
- **infra/** - Terraform IaC: Resource Group, Static Web App + custom domain, Cosmos DB (SQL API, free tier), DNS CNAME on existing zone.

## Common Commands

### Azure Functions

```bash
cd functions
npm ci              # CI uses `npm ci` - requires package-lock.json
npm run build --if-present
```

### Terraform

State lives in a platform storage account; backend is configured at init time:

```bash
cd infra
terraform init \
  -backend-config="resource_group_name=rg-platform-<env>-uks-01" \
  -backend-config="storage_account_name=stplatform<env>uks02" \
  -backend-config="container_name=<repo-name>" \
  -backend-config="key=terraform.tfstate"
terraform validate
terraform plan  -var-file="vars/prd.tfvars"
terraform apply -var-file="vars/prd.tfvars"
```

## Architecture

### Request Flow

Browser → Azure Static Web App (frontend/) → Azure Function API (`/api/UpdateVisitorCount`) → Cosmos DB (`visitorDatabase.visitorContainer`).

### Naming Convention

`${project}-${solution}-${environment}-${location}-${service}-<type>-01` - e.g. `sh-app-prd-uks-cve-rg-01`.

### Terraform Variables

- `infra/vars/dev.tfvars` - dev
- `infra/vars/prd.tfvars` - prd

Terraform: `1.14.8` (shared pipeline default; `required_version >= 1.9.0`). Providers: `azurerm >= 4.0 < 5.0`, `azuread >= 3.0 < 4.0`.

### CI/CD

Workflows live in the repository root under `.github/workflows/`:

- **portfolio-site.yml**: builds on pull requests, and deploys the site when `main` changes.
- **portfolio-infra.yml**: checks Terraform on pull requests, and applies it when `main` changes. It stops on an unexpected deletion or replacement.

Both deploy through the `portfolio` GitHub environment, which only `main` can use. Terraform state is in the `app-cvengine-portfolio` container.
