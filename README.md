<a href="https://fuse-inventory.dev/">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="UI/Fuse.Web/public/brand/fuse-inventory-logo-reverse.svg">
    <source media="(prefers-color-scheme: light)" srcset="UI/Fuse.Web/public/brand/fuse-inventory-logo-colour.svg">
    <img src="UI/Fuse.Web/public/brand/fuse-inventory-logo-colour.svg" alt="Fuse Inventory" width="340" height="144">
  </picture>
</a>

# Fuse Inventory

[![CI Pipeline](https://github.com/lazerduck/fuse-inventory/actions/workflows/ci.yml/badge.svg)](https://github.com/lazerduck/fuse-inventory/actions/workflows/ci.yml)
[![Docker Image](https://ghcr-badge.egpl.dev/lazerduck/fuse-inventory/latest_tag?trim=major\&label=latest)](https://github.com/lazerduck/fuse-inventory/pkgs/container/fuse-inventory)

[Website](https://fuse-inventory.dev/) · [Features](https://fuse-inventory.dev/features) · [Screenshots](https://fuse-inventory.dev/screenshots) · [Support & licensing](https://fuse-inventory.dev/licensing)

**Fuse Inventory** is a self-hosted application inventory and environment tracker designed for teams that want visibility without overhead.
It helps you describe what you have deployed, where it is deployed, and what dependencies, permissions, and accounts each system needs.

Part of [Fuse Industries](https://fuse-industries.dev/), a family of software and hardware projects built around your control. Explore our sibling project, [Fuse Vault](https://fuse-vault.dev/), a dedicated security device currently in development.

---

## ✨ Overview

Fuse Inventory lets development and DevOps teams:

* Map applications, environments, and platforms (servers, clusters, ACA, etc.)
* Record dependencies, databases, and accounts with linked grants and roles
* Capture how systems actually work — not just where they run
* Import and export core inventory and Uptime Kuma connections as YAML or JSON. Back up the Fuse data volume for a full restore.
* [Trace connections](docs/connected-inventory.md) between inventory records and follow publishers, consumers and subscriptions
* [Find application links](docs/connected-inventory.md#find-application-links) from PostgreSQL sessions, RabbitMQ consumers and Keycloak client IDs
* [Schedule discovery](docs/connected-inventory.md#schedule-discovery), review findings across connections and optionally accept repeated matches for trusted logins and queues
* Visualise applications and dependencies in a graph view with highlightable nodes
* Explore the blast radius of a change across connected systems
* Track risks, responsibilities, and documentation completeness
* [Find records and review bulk edits](docs/inventory-editing.md) for tags, missing application owners and account grants
* Browse inventory in read-only documentation mode
* Track changes with comprehensive audits
* Review documented access and configuration across services, track drift, and see which applications are affected. See the [integration review guide](docs/integration-reviews.md).
* Detect account and permissions drift with SQL integration
* Optionally resolve account drift by creating accounts and applying permissions

Fuse Inventory can also integrate with:

* **Uptime-Kuma** to display health information
* **Azure Key Vault** so you can assign, create, update, and view secrets based on your permissions
* **Azure App Configuration** to explore configuration alongside your inventory
* **RabbitMQ** to inspect virtual-host topology and compare documented queues and users. See the [RabbitMQ guide](docs/rabbitmq.md).
- **[PostgreSQL integration](docs/postgresql.md)** — Role discovery, inherited access and scoped privilege reviews, with separately authorized repair of a direct table grant.
- **[MongoDB integration](docs/mongodb.md)** — Read-only discovery, inherited roles and account matching by username and authentication database.
- **[Keycloak integration](docs/keycloak.md)** — Realm-scoped clients, service-account roles and OAuth account matching.
- **[Azure Cosmos DB integration](docs/cosmosdb.md)** — NoSQL container discovery, partition keys and indexing policies.
- **[Azure Service Bus integration](docs/servicebus.md)** — Queue discovery and namespace- and queue-scoped shared access policies.
* **Redis** to validate connections, discover ACL users and match them to documented accounts without changing Redis. See the [Redis integration guide](docs/redis.md).

Fuse Inventory treats applications as first-class objects, with environments, dependencies, and infrastructure supporting them.

It aims to bridge the gap between documentation, DevOps, and runtime state — keeping human knowledge aligned with live systems.

---
## Screenshots

See the [screenshot gallery on the Fuse Inventory website](https://fuse-inventory.dev/screenshots) for a tour of the interface and features.

---

## 🧠 Philosophy

Fuse Inventory is built to enable you to work the way *you* want.
It doesn’t enforce “best practices” or block actions — even if they might be risky.

Plain-text secret references are intended for URLs or pointers to secrets stored elsewhere, but Fuse won’t stop you from storing whatever you choose.

Similarly, if you configure full Azure Key Vault integration (read/create/update), you are responsible for securing the container and its volume, because the Key Vault client secret must be stored locally.

---

## 🚀 Quick Start

### 🐳 Using Docker (Recommended)

> **Stable and pre-release builds:** This README tracks `main`, so some features may not be in the stable `:latest` image yet. To try them, replace `:latest` with `:pre-release` in both commands below.

Pull and run the latest image from GitHub Container Registry:

```bash
# Pull the latest image
docker pull ghcr.io/lazerduck/fuse-inventory:latest

# Run the container with a persistent data volume
docker run -d \
  --name fuse-inventory \
  -p 8080:8080 \
  -v $(pwd)/data:/app/data \
  ghcr.io/lazerduck/fuse-inventory:latest
```

The application will be available at:
**[http://localhost:8080](http://localhost:8080)**

Published containers check GitHub Container Registry at startup and every six hours for a newer image on their own channel (`:latest` for releases or `:pre-release` for pre-releases). When the **About Fuse Inventory** badge appears, open it to see the available version. Deploy the updated image using your usual process. Source builds without a release channel skip the check.

---

### 📦 Using Docker Compose with demo data

The included `docker-compose.yml` builds the application from source and mounts `test-data/` as its persistent data directory. From a checkout of this repository, run:

```bash
docker compose up -d --build
```

Open **[http://localhost:8080](http://localhost:8080)** and sign in with the demo account:

- **Username**: Admin
- **Password**: Password

The demo environment includes sample configurations for accounts, applications, environments, datastores, and more. Changes made in the app are saved back into `test-data/`. For a fresh inventory, use the Docker command above with a separate data directory.

---

## 🔐 Security

Fuse runs entirely inside your environment — so you are responsible for securing the host, container, and data volume.

When given secrets or integration keys, Fuse stores them **on disk** so the system can use them when needed.
Most integration secrets are stored as supplied. The Entra client secret uses ASP.NET Data Protection with keys stored in the same data volume; protect and back up that entire volume.

Creating the first administrator account signs you in. Access defaults to **Fully Restricted**; expand **Change access level** during setup if you want anonymous reading or editing instead. Your choice applies when the account is created. The setup wizard then creates your first environment and opens a four-step guide to documenting an application and its deployed instance. Existing installations keep their chosen security posture.

You can change the access model in Security settings:

* **Unrestricted** — anonymous inventory reading and editing
* **Restricted Editing** — anonymous reading; changes require sign-in and the appropriate permissions
* **Fully Restricted** — sign-in required; roles control read and write permissions

Use roles to limit inventory editing and access to secret values.

Microsoft Entra sign-in supports group-derived roles alongside direct Fuse assignments, explicit account linking, and session revocation. See the [Entra setup and validation guide](docs/entra.md) for configuration, refresh behaviour, limitations, and validation results.

---

## MCP workflows

Enable the MCP server in **App Settings**, then connect a Streamable HTTP client to
`https://<your-fuse-host>/api/mcp`. Authenticate with an `x-api-key` header or a Fuse
session bearer token. MCP always requires authentication, regardless of the UI's
anonymous-access setting. API keys use their assigned roles; tool discovery and
execution both enforce those permissions. Generic inventory readers additionally
check the permission for the requested entity type.

For an inventory count or a complete list, use the paged reporting tools.

| Question | MCP tool and example arguments |
| --- | --- |
| How many applications are deployed in this environment? | `inventory_list_applications_page` with `{"environmentId":"<environment-id>","limit":1}`. Read `total` for the application count. |
| What uses this deployment and what does it use? | `inventory_relationships` with `{"kind":"Instance","id":"<instance-id>"}`. Follow incoming and outgoing links. |
| Which accounts are recorded? | `inventory_list_items_page` with `{"entityType":"Account","limit":100}`. The same tool accepts other inventory kinds such as `DataStore` or `MessageBroker`. |
| Which Redis connections are configured? | `inventory_list_integrations` with `{"provider":"redis"}`. Use the returned ID to look up findings for that connection. |
| What was last observed for this connection? | `inventory_list_findings` with `{"integrationId":"<integration-id>"}`. Each saved review appears once. |

Each report returns `items`, the filtered `total` visible to the caller, `offset`,
`limit` and `nextOffset`. Pages default to 50 items and accept up to 200. Pass
`nextOffset` as the next request’s `offset`, keeping the same filters, until it
is `null`. Each request reads current inventory, so additions and deletions during
a multi-page report can change the total or shift later pages. The original
`inventory_list_items` and `inventory_list_applications` still return arrays.

Findings use the latest **saved** check. `checkedAt` gives its time and
`lastVerifiedAt` gives the time of the most recent conclusive check. When the
latest attempt is inconclusive, `previousVerified` carries the earlier result
and its evidence if available. A pending review is awaiting its first check.
`sourceAvailable: false` means the configured
connection is gone. `scopeMatches: false` means the connection or principal has
changed since the evidence was saved. An absent or null `scopeMatches` means
Fuse could not verify the scope. A configured integration can have zero
saved reviews. Uptime Kuma, Key Vault and App Configuration are included in
connection reports and do not produce saved integration reviews.

Use `inventory_list_applications` to find the application and instance IDs, then
call `inventory_get_instance_access` with `applicationId` and `instanceId`.
It returns each visible SQL account or Azure Service Bus managed identity dependency
with its expected access, the latest stored observation, its status and the time of the check.
The tool requires `application:read`. The caller's roles determine visibility of each
principal, target, integration and its review evidence. An empty `rows` array means
the instance has no supported dependencies visible to the caller.

Secret creation and account creation are separate operations:

1. Use `inventory_list_secret_providers` to find a Key Vault provider and its
   capabilities. Use `inventory_list_secrets` to inspect existing names without
   retrieving values. Both require `secretproviders:read`; listing secrets also
   requires the provider's **Check** capability.
2. Call `inventory_create_secret` with `providerId` and `secretName`. Omitting
   `secretValue` uses Fuse's configured secure password generator. Supplying a
   value stores that value instead. Names must contain 1–127 letters, digits or
   hyphens. This requires `secretproviders:secrets:create` and the provider's
   **Create** capability. The result contains a `secretBinding`, never the value.
3. Pass that binding to `inventory_create_account`, or use
   `inventory_patch_account` to attach it to an existing account. These require
   `accounts:create` or `accounts:update`, respectively. Reading an account to
   obtain its current `updatedAt` for patching requires `accounts:read`.

Creation rejects an existing secret name, including disabled secrets, rather than
rotating it. The vault identity needs metadata-list and secret-set access; a failed
metadata check stops creation. Concurrent creates through one Fuse process are
serialized for the same vault/name, including provider aliases. Key Vault's set
operation is not an atomic create-only write, so this cannot prevent a simultaneous
write from another application or Fuse process. Explicit rotation remains a
separate REST/UI operation.

Named accounts conflict when target, authentication kind and exact, case-sensitive
username match. The check runs inside the store's write lock, including clones and
identity-changing edits. Existing duplicate records remain editable; unnamed
credentials are not deduplicated. A conflict identifies the existing account so a
client can inspect it instead of repeating a create. Accounts document inventory;
creating one does not provision a SQL principal.

Account creation, editing, deletion and cloning write audit events without secret
bindings or parameter values. Version history attributes requests to the signed-in
user or API key. With a shared key, attribution identifies the key rather than the
individual operating the client.

---

## Platform agent reporting

Fuse images built from this source include a self-contained reporting agent for Debian and Ubuntu systemd hosts on AMD64 and ARM64. In **Platforms**, choose **Agent** beside a server or container host, or **Node agents** beside a cluster and select the node. Sign in as an administrator or with the `platforms:manage-agents` permission, choose **Set up agent**, and paste the command on that host within 15 minutes. Open the page at the address the server can reach.

The command verifies the installer and package, then tests the encrypted connection before installing the service. A non-root operator needs `sudo` for the installation step. The agent checks in about every 30 seconds. Open the platform or node's **Agent** panel to see its hostname, agent version and last contact. Fuse marks a check-in overdue after 90 seconds and shows **No contact** after five minutes.

Open **Inventory → Registered devices** to see enrolled servers, container hosts and cluster nodes together. A device appears after its first service check-in. Use **Offline** for devices that have missed five minutes of check-ins, or **Updates pending** for devices whose latest APT assessment reported available packages. Select a device to open its reporting panel.

- **[Docker discovery](docs/connected-inventory.md#discover-docker-workloads)** is optional. Enable the separate collector and label selected services to review proposed hosting links in **Discovery**.
- **Current usage** shows whole-host CPU average and peak, available and total RAM, space on local filesystems, and GPU utilization where the installed driver exposes it. The CPU peak is the busiest sampled interval in a report. Each CPU sample spans at least five seconds. Unsupported readings appear as unavailable.
- **Usage history** offers one-hour, one-day, seven-day and 30-day views. Fuse retains 30-second buckets for 24 hours and five-minute summaries for 30 days. Gaps show when readings were unavailable.
- **OS updates** shows updates available from the host's local APT index, packages held or kept back, and the reboot indicator when available. The worker checks on startup, about every six hours, and after installed packages change. A signed-in operator with `platforms:check-updates` can request a new assessment at the next check-in. The assessment simulates an upgrade using the host's existing indexes. Hosts refresh their indexes on their own schedule. The panel shows the last successful index refresh when APT recorded it.

Healthy check-ins are silent in the host journal. If a check-in fails to reach Fuse or receive its acknowledgement, the worker logs the first failure, one reminder per hour while retries continue, and one recovery message when Fuse acknowledges a check-in again. View these events with `journalctl -u fuse-agent`.

On the host, use `fuse-agent status`, `sudo fuse-agent stop` and `sudo fuse-agent start`. Run `sudo fuse-agent upgrade` to install the agent version served by the paired Fuse instance. For the original check-in-only agent, choose **Get upgrade command** in the platform's **Agent** panel and run it on the existing host. Both upgrade paths retain the enrolment and verify the upgraded service's check-in. To remove the agent, revoke access in Fuse and run `sudo dpkg --purge fuse-agent` on the host. Revoking or replacing an agent deletes its usage history.

**Using NGINX on a trusted LAN.** Keep your existing Fuse URL and port. Forward ordinary `/agent/` downloads to the same Fuse backend as the UI and enable WebSocket upgrades on `/agent/connect`. If your proxy already forwards upgrades for all Fuse routes, it is ready. For example, alongside an existing catch-all proxy location, use the same upstream address in this block:

```nginx
location = /agent/connect {
    proxy_pass http://fuse-app:8080;
    proxy_http_version 1.1;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection "upgrade";
}
```

On plain HTTP, the local network is trusted to deliver the initial command and protect the signed-in operator's session. The paired worker verifies Fuse's pinned public key and uses TLS inside the WebSocket. The installer verifies a signed package manifest using the build-specific public key embedded in the installer. Include the reporting database and `agent-identity/` directory in full-volume backups to preserve pairings.

For development with `dotnet run`, first run `sh Agent/build-assets.sh /tmp/fuse-agent-assets 0.0.0` at the repository root, then set `Agent__AssetsDirectory=/tmp/fuse-agent-assets` for the API process. Docker builds include these assets automatically.

## 🧬 Core Model

Fuse Inventory’s model reflects how real systems are structured:

* **Environments** — top-level groupings (e.g., `dev`, `test`, `live`)
* **Applications** — codebases or hosted products
* **Instances** — an application deployed into an environment, with URLs and dependencies
* **Dependencies** — links to other applications, datastores, or external services
* **Accounts** — credentials associated with dependencies (API keys, SQL users, etc.)
* **Datastores** — SQL, Redis, RabbitMQ, etc., scoped to an environment
* **External Resources** — third-party services (payment providers, email platforms, etc.)
* **Platforms** — optional; servers or container platforms an instance runs on
* **Tags** — flexible labels that can be applied to almost anything

---

## 🛠️ Tech Stack

Fuse Inventory is built with:

* **.NET 10** for the API
* **Vue 3 + Quasar** for the UI
* In-memory data model with write-back to disk as JSON files
* **LiteDB** for audit storage
* Single-container deployment with persistent data volume

---

## 🧪 Test Commands

Use the current .NET 10 SDK. Use test categories to split fast unit tests from Docker-backed integration tests.

```bash
# Fast unit tests (excludes integration tests that need Docker)
dotnet test API/Fuse.Tests/Fuse.Tests.csproj --filter "Category!=Integration"

# Integration tests only (requires Docker)
dotnet test API/Fuse.Tests/Fuse.Tests.csproj --filter "Category=Integration"
```

Integration tests currently include API auth middleware end-to-end tests and SQL inspector tests that run against Testcontainers SQL Server.

To generate the same coverage report as CI, run from the repository root with Docker running:

```bash
dotnet tool restore
dotnet test --configuration Release /p:AltCover=true '/p:AltCoverAssemblyFilter=Fuse\.Tests'
dotnet tool run reportgenerator -- -reports:API/Fuse.Tests/coverage.xml -targetdir:coverage -reporttypes:Cobertura '-assemblyfilters:+Fuse.*'
```

Coverage tools are pinned in `.config/dotnet-tools.json`. CI installs an isolated .NET 10 SDK and runs on Ubuntu 26.04, including a native ARM64 container smoke check. Browser test setup is documented in [Tests/Playwright](Tests/Playwright/README.md).

Dependabot checks npm, NuGet, GitHub Actions and container image references weekly. Compatible minor and patch version updates are grouped; major version updates remain separate PRs for compatibility review. npm and NuGet security fixes are grouped separately.

---

## 📌 Current Status

Fuse Inventory is under active development, but the core data model is stable and backward-compatible across minor versions.

---

## 🛣️ Roadmap

See [the feature backlog](IMPROVEMENTS.md) for pending work and completed improvements, and [the Scrum Poker plan](SCRUM_POKER_PLAN.md) for its remaining verification tasks.

Check out the [Project Board](https://github.com/lazerduck/fuse-inventory/projects?query=is%3Aopen).

