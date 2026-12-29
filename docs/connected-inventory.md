# Explore and reconcile inventory

Start with a specific question, such as “Which services would lose order confirmations if this queue went down?”

1. Open **Insights → Relationships** and search for the queue by name. The broker and environment help distinguish similar names.
2. In **Incoming**, look at which instances publish and consume. Open an instance to follow its hosting, account, identity, ownership and checks. Use the trail to step back.
3. Choose **Trace connection** to see a shortest visible path to another resource. Reverse the path or open any step to explore its neighbours. The URL preserves both endpoints.
4. Choose **Preview impact** on the queue. A subscription limits the preview to its own consumers and their dependants. A topic includes its publishers and consumers. A whole broker includes all documented dependencies on it.

A trace can cross shared infrastructure, ownership, risk or access. The arrows show what Fuse has recorded. Use Blast Radius for operational impact. Neither view measures live traffic.

## Start on a record

Application, instance, platform, data store, broker, external resource, account, identity, risk and position documentation pages include a **Relationships** overview. The named groups are shortcuts into the embedded explorer. On a risk, follow the owner and approver separately or open the affected resource. An approver assignment does not mean the risk has already been approved. Choose **Full explorer** for the search and trace tools. Instance health appears when an existing monitoring result is available.

The inventory graph, documentation explorer, impact preview and MCP report use a common, permission-filtered projection. The graph keeps its deployment-level layout. The explorer also shows individual queues, topics, subscriptions and related records. Accounts can lead to a secret provider without disclosing a credential or its secret name. Inspect the access context on a dependency to distinguish a configured account from a standalone grant.

The **Checks** filter includes reviews linked manually or through an account, identity or connection. Each review appears once per instance, even when more than one association applies. Removing an account or identity does not turn its review into a check on every user of the connection. **Needs review** means Fuse cannot tie the last observation to the current connection and principal. Check the source and save the expectation again before refreshing it. The timestamp still identifies the last attempt.

- The REST endpoint is `GET /api/relationships`. Links use type-scoped resource keys. Resource visibility requires the corresponding inventory read permissions, and a link needs both endpoints.
- For MCP, call `inventory_relationships` with `kind`, `id` and optional `offset` and `limit`. Use `Instance` for a deployment or `Application` for its parent. Pass the broker ID as `parentId` when querying a queue, topic or subscription. Follow the returned resource IDs to keep exploring.
- When the target of an older dependency is an application, Fuse looks for a single instance in the source environment. Missing, ambiguous or duplicated instance IDs produce a warning. The source record stays unchanged.

## Record the meaning of a dependency

Use the dependency editor on an instance or in the graph. Existing dependencies default to **Depends on**. Add a brief purpose and choose the appropriate interaction.

| Target | More specific interactions |
| --- | --- |
| Application instance or external resource | Calls |
| Data store | Reads from, writes to, reads and writes |
| Message broker | Publishes to, consumes from |

Choose the whole broker or a specific queue or topic. A consumer can select a subscription documented on that topic. Queue and topic IDs survive ordinary edits. When using the API, include the ID for a rename. An imported queue keeps its observed name. Change dependencies before removing a channel or subscription that they reference. A full replacement should include every field you want to retain.

Blast Radius follows operational relationships in reverse. A full dependency can make an instance unavailable. A partial dependency suggests degradation. A vault or configuration provider outage marks consumers at risk because they may need their next credential or configuration refresh later. When several paths reach an instance, the strongest impact wins. The preview counts each instance once.

## Inspect integration connections

Open **Discovery → Connections**. Choose one connection or all eligible connections, then **Inspect**. This reads the provider and compares the result with the current inventory. No item is imported during this step.

| Provider | What Fuse compares |
| --- | --- |
| PostgreSQL | Login roles at the configured data store |
| Redis | ACL users on the connected server |
| MongoDB | Users by name and authentication database |
| RabbitMQ | Queues within the virtual host and users on the broker |
| Azure Service Bus | Queue paths in the namespace, including case and path-separator aliases |
| Keycloak | Clients in the realm, their native IDs and owning application instances |

You need `integrationreviews:read`, `integrationreviews:import`, the provider read permission and access to the destination. Account results require `accounts:read`. If a broker user can see queues only, account names are omitted.

- **New** creates a record after confirmation. **Documented** reuses the record and attaches its source. **Needs owner** requires a choice of instance for the client.
- **Linked** means the observed identity matches an existing source link. You can optionally link an account or queue to another instance. Choose a direction for the queue when known.
- **Conflict** means Fuse cannot safely identify a single record. Inspect the suggested source before editing.
- **Not observed** means a previous import was absent from a complete listing of its scope. Check for a rename, access change or configuration change first. Partial or denied listings cannot establish absence in the affected scope.

Review the destination and dependency in the preview, then confirm. The server binds a preview to the user for ten minutes, checks current permissions, re-reads the provider and validates the inventory update. A changed destination, identity or scope can require a new preview. Existing records and links are reused on repeat imports. Provider credentials, permissions and running services stay unchanged.

**Inspect** is a one-off comparison. To keep findings between visits, use [Schedules](#schedule-discovery). For recurring checks of a documented expectation, see [integration reviews](integration-reviews.md).

## Find application links

Use **Find links** on a record in **Relationships** to check its visible connections. For example, start on an Orders database to find applications that use it. Start on an instance to check the databases and brokers in its environment and any eligible Keycloak realms. Applications include all their visible instances. For a broader comparison, use **Discovery → Connections → Inspect**. Opening a record alone does not contact providers.

| Source | Evidence to supply | What Fuse can propose |
| --- | --- | --- |
| PostgreSQL | Set `application_name` on a client connection. The inspector needs visibility of its session and login role in the configured database. | A database dependency using the exact observed login. The session alone cannot establish read or write intent. |
| RabbitMQ | Give the consuming connection a client-provided name. The management user needs access to queue topology, consumers and named connections in that virtual host. | A **Consumes from** dependency on the exact queue. A registered consumer does not prove message delivery. |
| Keycloak | Make the client ID visible to the realm inspector. | A possible owner for the client registration. The registration alone cannot establish sign-in activity. |

For example, `invoice-processor` matches **Invoice processor**. Case, spaces, hyphens, dots and underscores can differ. Fuse preserves word boundaries and requires a single matching instance in the destination environment. A realm has no destination environment, so its client ID must identify one instance across the whole inventory. Missing, ambiguous or potentially truncated names are skipped. Multiple sessions for the same application and login appear together.

1. Select **Evidence** to see the source, time and reason. **Inferred** is a suggestion based on a name supplied by a client or administrator. **Documented** agrees with inventory. **Check mapping** points to a different existing account, direction or owner and leaves it unchanged.
2. Select **Review link** to recheck a suggestion and preview the exact changes. The application, login or queue, and direction are already selected. Cancel to leave inventory unchanged.
3. **Confirm link** rechecks the evidence, destination and permissions. If the evidence disappears, run **Check again** or inspect later. New database and queue dependencies initially use full impact. Edit the instance to set a different severity or describe its purpose. Client ownership creates an OAuth account on the instance.
4. Choose **Explore relationships** to follow the confirmed link. The recorded date describes a past confirmation. A later scan with no activity never removes the relationship.

Application links require `application:read` in addition to inspection permissions. Saving a dependency needs `application:instance:update`. Creating or adopting an account or queue also requires its usual inventory write permission. No provider grants, credentials or broker messages are changed.

The optional activity read is limited to 500 rows per list and a ten-second deadline. It reads connection metadata only. Session names, broker connection identifiers, SQL query text and message contents are never stored as evidence. One-off suggestions live in the open view. Scheduled discovery stores findings in the review queue. Only confirmed inventory contributes to the graph and impact calculations.

## Schedule discovery

Every connection starts with scheduling and automatic changes off. Open **Discovery → Schedules** and choose **Set up** next to a saved connection. You can also open its settings directly after inspecting it in **Connections**.

1. For a single saved check, choose **Manual only → Save and scan**. For a recurring check, choose an interval from 15 minutes to 7 days. The first check becomes due when you save.
2. PostgreSQL, RabbitMQ and Keycloak start with application links. Select **Also include new inventory and changes** to include individual accounts, queues, clients, conflicts and missing imports. Redis, MongoDB and Azure Service Bus always use the inventory comparison.
3. Leave **Auto-accept links** off to review every change. Save the schedule. Check **Latest scan** for coverage and use the pending count to open the queue for that connection.
4. Use **Run now** to update findings without waiting for the next run. It cannot trigger automatic approval or add a qualifying check. **Pause schedule** keeps the queue and stops recurring scans. Removing a schedule clears its findings and rules. Inventory and audit entries remain.

The Fuse server checks for due work every 30 seconds and processes up to eight connections per pass. Busy servers can start later. Each connection has a single active scan with a three-minute timeout. If Fuse stops mid-scan, the claim expires after four minutes. A failed or interrupted scan, or a whole missed interval, breaks the series of qualifying checks. Editing a schedule resets the count.

### Review findings

Open **Discovery → Review queue**. Search by application, observed name or scope, or filter by connection. Two sessions using the same login for the same application produce one finding. Its **Evidence** distinguishes how many sessions were visible in one scan from how many scans saw the match.

| View | What you can do |
| --- | --- |
| To review | Read the evidence, then preview the changes. **Review** checks the live source. Confirmation checks again and records the decision with the inventory change. Conflicting mappings and missing records need investigation. |
| Accepted | Distinguish manual acceptance, automatic acceptance and items already saved in inventory. From **Relationships**, use **View discovery evidence** to return to a retained decision for a confirmed dependency or client owner. |
| Dismissed | Hide an unwanted suggestion from the shared work list. A repeated observation leaves it dismissed. **Reopen** returns it to manual review. |
| Earlier | A later scan could not confirm the finding. Review connection access and run another scan. Fuse never removes an existing inventory record because a signal disappeared. |

A scan or decision can invalidate an open preview. Refresh the queue and inspect the new evidence. Confirming the same suggestion from **Connections** or **Find links** also closes its matching pending review. The saved report contains observed inventory names and scopes, matched applications, counts, times and decisions. Each connection keeps up to 500 findings from its current scan and 500 earlier findings. A result limit warning blocks automatic changes for that scan. The queue is a working history. Use the audit log for changes over time.

### Allow a rule to accept a link

For example, import the existing PostgreSQL login `orders_reader` from the Orders connection. In the schedule editor, enable **Auto-accept links**, select that trusted login, choose **2** consecutive scheduled checks and save. If two sessions named `invoice-processor` use the login, they count as one check. A second complete scheduled scan must see the same unique match to **Invoice processor** in the Orders environment. Fuse reads the provider once more before adding the dependency.

Clients supply their own application names. Only enable a rule for dedicated logins or queues used by trusted clients. A rule selects 1–50 existing records imported through that connection and requires 2–5 consecutive scheduled checks. It can add a **Depends on** dependency using an existing PostgreSQL account or a **Consumes from** dependency using an existing RabbitMQ queue. A new dependency starts with full impact. Review its severity in the instance editor.

- Shared or ambiguous activity, a different existing mapping, partial visibility and other applications using the record keep the proposal in manual review. A broker can list a queue completely while lacking user visibility. Its overall scan still has limited coverage.
- Rules cannot create accounts, queues, clients, applications or provider grants, change a credential, replace a dependency or assign a Keycloak owner. If a previously accepted dependency is removed, the retained finding requires a person to review it before it can be added again.
- Manual review and automatic approval both recheck the destination and evidence. Approval also checks the current inventory, rule, owner and decision before committing. Fuse verifies up to eight qualifying links per run. The audit log records the schedule owner and the identifiers of the rule revision, finding, inventory record and run.

### Access and changes

The review queue follows the same visibility and import permissions as **Connections**. Saving, running and managing a schedule, including dismissing or reopening findings, requires a signed-in administrator or a directly assigned role with inspection permissions plus `integrationreviews:manage` and `integrationreviews:refresh`. Application matching also requires `application:read`. Auto-accept additionally requires `application:instance:update`. Temporary group membership, API keys and permissions implied by an unrestricted site cannot authorise a background schedule.

The user saving the schedule becomes its owner. Fuse rechecks their direct permissions and the selected connection. A disabled owner, revoked permissions or a changed connection or trusted record can suspend scanning. Review the destination, select trusted records again if appropriate and save with an authorised account. The schedule and decisions live in the server data directory. An inventory configuration export does not transfer them to another server.

## Discover Docker workloads

Discovery is off by default. Use a Debian or Ubuntu systemd host with Docker Engine, `/usr/bin/docker`, the `docker` group and the local `/var/run/docker.sock`. Pair or upgrade the [platform agent](../README.md#platform-agent-reporting) first. The agent must be running.

1. Open **Discovery → Docker workloads → Set up Docker discovery**. Choose an existing instance if you want an exact ID match.
2. On a host you administer, enable the separate socket-activated collector.

   ```sh
   sudo systemctl enable --now fuse-agent-docker.socket
   ```

   The collector runs with Docker group access, which grants powerful control over the host. Treat this as a privileged opt-in. The ordinary reporting worker keeps its existing permissions. The collector only runs a fixed container listing and has no need for Fuse credentials. Do not mount the Docker socket into the Fuse server.

3. Add labels to the service you want to include, then redeploy that service. Omit the second label for name matching or replace the placeholder with an application **instance** ID.

   ```yaml
   services:
     orders:
       labels:
         io.fuse-inventory.discover: "true"
         io.fuse-inventory.instance-id: "<instance-uuid>"
   ```

4. Allow a check-in, normally about 30 seconds. A current report shows up to 50 running, opted-in containers. The worker sends the container ID, name, image, Compose project and service, and a validated instance hint or invalid-hint flag. It omits environment variables, arbitrary labels, command lines, mounts and logs. Keep sensitive information out of names and images.
5. Open **Review link** or **Match instance**, preview the change and confirm. When there is no host on the instance, Fuse sets it. An existing matching platform gains supporting evidence. A cluster node identifies the observation source while the instance is hosted on the cluster. Discovery will not move an instance away from a different platform.

Viewing requires `platforms:read` and `application:read`. Confirmation also requires `application:instance:update`. The user-bound preview expires after five minutes. Fuse rechecks the latest eligible report and the inventory before saving.

| Evidence | What happens |
| --- | --- |
| Exact ID label or unique service name | Suggests a match for review |
| Several matching deployments | Asks which instance and environment to use |
| Conflicting labels or existing host | Blocks the link |
| Confirmed Compose service redeployed | Recognises its project and service on the same enrolled host, including replicas |
| Standalone container replaced | Recognises the same exact name on that enrolled host |
| Previously confirmed service absent | Flags it only after a complete report from the original enrolment. Keeps the documented host |
| Inspection fails or check-in is at least two minutes old | Shows available historical context and disables confirmation |

The latest listing is held in the reporting store. Confirmed inventory holds opaque workload and source references plus the confirmation time. Manually changing an instance’s platform clears its Docker evidence. Replacing the agent starts a new source of observations. The previous confirmation is historical.

To stop reporting new container metadata, disable the socket. The next successful check-in without a collector clears the cached listing. Previously confirmed inventory stays in place.

```sh
sudo systemctl disable --now fuse-agent-docker.socket
```
