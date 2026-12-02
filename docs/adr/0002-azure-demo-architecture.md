# ADR 0002: Azure demo architecture

- Status: Accepted, not yet applied
- Date: 2026-11-27

## Context

The portfolio needs a public demo that stays live for 48 hours and costs under ten
dollars. It must show a real database, a real deployment and production-shaped controls without
turning into a permanently operated service. The reviewer needs no credentials, and anonymous
visitors must not be able to write to the database.

## Decision

One resource group, deleted at teardown, containing:

- A VNet with a /23 subnet delegated to `Microsoft.App/environments` for Container Apps and a
  separate /24 for private endpoints.
- Azure Container Apps: a public `web` app running nginx, and an internal-only `api` app. The web
  app proxies `/api` and `/health` to the API over the environment's internal DNS.
- PostgreSQL 16 Flexible Server, B1ms, 32 GB, with public network access disabled and a private
  endpoint plus `privatelink.postgres.database.azure.com` DNS zone.
- Azure Container Registry Basic with the admin account disabled. A user-assigned managed identity
  has `AcrPull` and `Key Vault Secrets User`; both apps and the bootstrap job use it.
- Key Vault with RBAC authorization holding the PostgreSQL password and connection string. Container
  Apps resolve the connection string through a Key Vault secret reference, so it is never a plain
  environment variable.
- Log Analytics and workspace-based Application Insights, with a 1 GB daily cap.
- A manually triggered Container Apps Job that runs the API image with `--bootstrap`: creates the
  `meterwatch` database if absent, applies EF Core migrations and seeds the demo once.
- Scale-to-zero for both apps, maximum two API replicas.
- Terraform `azurerm` 5.x with remote state in a separate storage account, and GitHub Actions OIDC
  for plan, deploy and destroy.
- An Azure Automation account in the state resource group holds a one-time schedule that deletes the
  demo resource group 48 hours after the deploy. Its system-assigned identity has `Contributor` on
  the demo resource group only.

The public API keeps `Features:WritesEnabled=false`. The write path stays local and in E2E tests.

## Consequences

Positive:

- The database has no public endpoint; only the Container Apps environment can reach it.
- No stored cloud credentials: GitHub exchanges an OIDC token for a short-lived Azure token.
- Scale-to-zero, B1ms and the 48-hour window keep the demo cost near five dollars.
- The bootstrap job makes database creation and migrations repeatable without opening the server to
  the internet.
- The whole demo is one resource group, so teardown is one delete.
- The 48-hour schedule caps the spend even if nobody is available to tear down manually.

Negative:

- ACR and Key Vault still have public endpoints. Locking them down needs private endpoints and
  additional fixed cost, which is not justified for a two-day demo.
- The subscription-scoped `User Access Administrator` role in the bootstrap script is broad. A
  dedicated demo subscription is strongly preferred.
- Terraform state contains the generated PostgreSQL password. The state account is private, TLS 1.2
  only and access is role-based, but state encryption with a customer key is out of scope.
- No NAT gateway: outbound IPs are not stable. Nothing in the demo depends on allow-listing them.
- Single region, no zone redundancy, seven-day backups, no disaster recovery.
- The first apply needs two passes: create the registry, push images, then create the apps. The
  workflow handles this with a targeted apply.

## Alternatives considered

- **App Service + public PostgreSQL firewall.** Cheaper to reason about, but weaker evidence of
  private networking and container operations.
- **Container Apps without VNet integration.** Simpler, but the database would need a public
  endpoint or a much more expensive private link setup outside the environment.
- **Azure Static Web Apps for the front end.** Good fit for a static React build, but it splits the
  demo across two services and loses the nginx proxy that mirrors local Compose.
- **Permanent deployment.** Rejected: the brief is a short portfolio window, not an operated
  product.
