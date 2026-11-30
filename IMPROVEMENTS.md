# Fuse-Inventory — Feature backlog

The November sweep combines browser observations and source review. The original backlog below records features found in the application and infrastructure repositories. See also the [Scrum Poker plan](SCRUM_POKER_PLAN.md) and [UI test plan](Tests/UI_TEST_PLAN.md).

## November application sweep

On 29 November 2026 the browser sweep opened 53 distinct views at desktop and phone widths in a populated SQL and Service Bus lab. It covered the dashboard, inventory lists and editors, read-only records, graph and insights, all integration landing pages, roles, settings, logs and Scrum Poker. Source review also covered snapshot storage, import/export, deletion and device reporting. Provider-specific writes and release installation were outside the live sweep.

The first fixes protect saved account targets during edits, identify references that block environment deletion, align dashboard documentation counts with the detailed report, restore cleared Home filters and make mobile deep links open with their content accessible. The configuration screen now lists what the inventory export contains.

| Priority | Improvement | Evidence and next step |
| --- | --- | --- |
| 1 | Protect linked records on deletion | Source review found that data-store deletion checks Redis, PostgreSQL, MongoDB and Cosmos DB connections but skips SQL. Tag deletion relies on uneven snapshot validation across tagged records. Test the delete paths against persisted inventories and give operators an actionable result for every link that must be removed or reassigned. |
| 2 | Preview inventory imports and test restoring a fresh installation | The nine exported collections can include an application dependency on a message broker whose definition is outside the file. Show unresolved references and changed records before import. Verify portability and full-volume recovery separately, using a fixture with accounts, brokers and reviews. |
| 3 | Search inventory using the labels users see | The accounts and data-store tables display target, environment or tag names while filtering some columns by ID. Home also renders a broker dependency as a GUID even when its name is available on the instance. Use the resolved display labels for search and add a distinct filtered-empty state. |
| 4 | Distinguish missing observations from a healthy or empty estate | Service Health defaults to zero counts when its overview is unavailable. A failed history request can show “No state changes recorded.” Registered Devices hides its list and open details after a failed background refresh. Retain the last successful observation, show its age and allow a retry. |
| 5 | Make environment automation report exactly what it changed | The create-instances action can populate missing URIs on an existing instance and count it as created. Separate created, updated and skipped results and make the confirmation explain which existing fields it can fill. |
| 6 | Keep inventory context during navigation | Clicking Edit on the Orders data store in Home opened the general list. An unknown URL showed a blank page, and all sampled routes had the same browser title. Open the selected record directly, give each page a useful title and recovery path, and preserve filters when returning to the graph. |
| 7 | Make room invitations reliable on LAN deployments | The Scrum Poker copy action can report success when the Clipboard API is unavailable on an HTTP origin. Confirm the write succeeded or show the selectable room code and invite link. |

## Pending features and enhancements

- [ ] **Webhook notifications:** publish inventory/audit events to configured destinations. No outbound notification implementation found.
- [ ] **Metrics export / Grafana integration:** expose Fuse metrics for external monitoring. `KumaMetricsService` consumes Kuma's Prometheus metrics; it does not export Fuse metrics.
- [ ] **Scheduled/off-site backups:** add scheduling, timestamped history, and optional remote destinations. JSON/YAML export and a local pre-import `fuse-data.bak` archive already exist (`ConfigController`, `ConfigService`, `JsonFuseStore`).
- [ ] **Inventory import validation and preview:** show proposed additions/changes and validation results before applying a configuration import. Parsing and pre-import backup exist, but the current import immediately merges data; SQL permission import dialogs are separate.
- [ ] **Entity version comparison:** expose a readable before/after comparison between inventory versions. Application activity now compares fields, instances, and dependencies. Comparison for other entity types remains open.
- [ ] **Bulk inventory edits:** support changes across selected applications/instances and other entities. SQL permission bulk resolution already exists; general bulk editing was not found.
- [ ] **Kubernetes / Helm packaging:** provide a chart and deployment guidance. No chart found in either local repository.
- [ ] **Fuse/integration health indicator in navigation:** service health pages and instance health cards already exist. A global indicator backed by Fuse component health / integration connectivity remains unimplemented; distinguish this from monitored application health.

## Pending repository maintenance

- [ ] Add a human-readable `CHANGELOG.md`.
- [ ] Add `CONTRIBUTING.md`, issue templates, and a pull request template. `.github/workflows/ci.yml` exists, but contributor templates were not found.
- [ ] Add a root `.editorconfig`.

## Implemented from the original backlog

- [x] **Health endpoints:** `HealthController` exposes `/api/health/live`, `/api/health/ready`, and `/api/health/status`; readiness/status can return 503.
- [x] **Correct solution filename:** the root solution is now `fuse-inventory.sln`.
- [x] **Retention and cleanup:** version-history, audit-log, and system-log retention settings exist in `AppSettingsPage.vue`; workers are registered in `FuseCodeModule.cs`, with retention tests.
- [x] **First-run onboarding:** `InitialSetupWizard.vue`, `CheatSheetDialog.vue`, and `useOnboardingTour.ts` are wired into `App.vue`.

## Scrum Poker follow-up

The backend, frontend, and a two-context Playwright journey exist. See [the updated plan](SCRUM_POKER_PLAN.md) for remaining concurrency, lifecycle, privacy, and disabled-state verification. Test presence is not a fresh passing run.

## Roadmap items needing definition

The README previously listed “additional Azure Key Vault tooling” without acceptance criteria. Existing Key Vault secret-management tooling is documented in [features.md](features.md); define the specific additional capability before treating this as actionable work. Guided setup is already implemented; further usability improvements need similarly specific scope.
