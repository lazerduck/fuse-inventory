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

Connection inspection is on demand. For recurring checks of a documented expectation, see [integration reviews](integration-reviews.md).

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
