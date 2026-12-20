# Fuse Inventory polish backlog

Small improvements to batch when there are a few around the same workflow. Capture what someone was trying to do, what got in their way, and what would make it easier.

## Ready to pick up

- [ ] **Tell people what Documentation search can find.** It already matches recorded instance base URLs and account usernames, but the search hint only mentions names, environments, owners and tags. Add a short hint such as “Try an app name, hostname, or account username.” No new search or indexing needed.

## Verify before changing

- [ ] **Test the SQL account round trip.** From a filtered Documentation catalogue, open an application, choose its production instance, follow the SQL account link in Instance access, then use the Documentation breadcrumb. Check that it restores the original search and category. Normal in-app links already use the router to carry that context; add explicit coverage, not a new navigation system.
- [ ] **Check whether opening a related record in a new tab should preserve the same return link.** In-app navigation can carry the catalogue filters, but a bare link opened in a new tab doesn’t have that history. Only change this if it gets in the way of comparing records.
