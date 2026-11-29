<template>
  <section
    v-if="store.hasPermission('integrationreviews:read')"
    class="review-findings"
  >
    <h2 class="text-h6">Integration findings</h2>
    <p v-if="error" role="alert">{{ error }}</p>
    <q-linear-progress
      v-else-if="busy"
      indeterminate
      aria-label="Loading integration findings"
    />
    <p v-else-if="!rows.length">No integration reviews are linked here.</p>
    <q-list v-else bordered separator class="findings-list">
      <q-item
        v-for="{ review } in rows"
        :key="review?.id"
        clickable
        class="finding"
        :to="{ name: 'integrationReviews', query: { review: review?.id } }"
      >
        <div class="finding-copy">
          <strong>{{ review?.name }}</strong>
          <span v-if="review?.lastAttempt?.evidence?.summary" class="finding-summary">
            {{ review.lastAttempt.evidence.summary }}
          </span>
        </div>
        <div class="finding-meta">
          <span class="finding-status" :class="review?.lastAttempt?.evidence?.status">
            {{ reviewStatusLabel(review?.lastAttempt?.evidence?.status) }}
          </span>
          <span v-if="review?.lastAttempt?.checkedAt" class="finding-time">
            Last checked
            <time
              :datetime="review.lastAttempt.checkedAt.toISOString()"
              :title="review.lastAttempt.checkedAt.toLocaleString()"
            >{{ checkedTime.format(review.lastAttempt.checkedAt) }}</time>
          </span>
        </div>
        <q-icon name="chevron_right" class="finding-arrow" size="20px" aria-hidden="true" />
      </q-item>
    </q-list>
  </section>
</template>
<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from "vue";
import type { ReviewView } from "api/client";
import { useFuseStore } from "../../stores/FuseStore";
import { useFuseClient } from "../../composables/useFuseClient";
import { reviewError, reviewStatusLabel } from "./reviewDisplay";
const props = defineProps<{
  accountId?: string;
  applicationId?: string;
  instanceId?: string;
  targetId?: string;
}>();
const client = useFuseClient(),
  store = useFuseStore();
const checkedTime = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });
const rows = ref<ReviewView[]>([]);
const busy = ref(false),
  error = ref("");
let pending: AbortController | undefined;
onBeforeUnmount(() => pending?.abort());
watch(
  () => [
    props.accountId,
    props.applicationId,
    props.instanceId,
    props.targetId,
    store.hasPermission("integrationreviews:read"),
    store.currentUser?.id,
    store.userPermissions,
    store.posturePermissions,
  ],
  async () => {
    pending?.abort();
    const ctl = new AbortController();
    pending = ctl;
    rows.value = [];
    error.value = "";
    busy.value = false;
    if (
      !store.hasPermission("integrationreviews:read") ||
      ![
        props.accountId,
        props.applicationId,
        props.instanceId,
        props.targetId,
      ].some(Boolean)
    )
      return;
    busy.value = true;
    try {
      const result = await client.reviewsList(
        props.accountId,
        props.applicationId,
        props.instanceId,
        props.targetId,
        ctl.signal,
      );
      if (!ctl.signal.aborted) rows.value = result;
    } catch (e) {
      if (!ctl.signal.aborted) error.value = reviewError(e);
    } finally {
      if (!ctl.signal.aborted) busy.value = false;
    }
  },
  { immediate: true },
);
</script>
<style scoped>
.review-findings {
  margin: 1.4rem 0;
  overflow-wrap: anywhere;
  container-type: inline-size;
}
.review-findings:first-child { margin-top: 0; }
.review-findings h2 {
  margin: 0 0 0.65rem;
}
.findings-list {
  background: var(--fuse-card-bg);
  border-color: var(--fuse-panel-border);
  border-radius: 6px;
}
.finding {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto auto;
  gap: .4rem 1rem;
  align-items: center;
  padding: .85rem 1rem;
  color: var(--fuse-text);
}
.finding-copy, .finding-meta { display: grid; gap: .25rem; }
.finding-meta { justify-items: end; }
.finding-summary, .finding-time, .finding-arrow { color: var(--fuse-text-muted); }
.finding-time { font-size: .8rem; }
.finding-status {
  padding: .15rem .55rem;
  border-radius: 1rem;
  background: var(--fuse-status-na-bg);
  font-size: .8rem;
}
.finding-status.Matched { background: var(--fuse-status-in-sync-bg); }
.finding-status.Drift { background: var(--fuse-status-drift-bg); }
@container (max-width: 36rem) {
  .finding { grid-template-columns: minmax(0, 1fr) auto; }
  .finding-meta { grid-column: 1; justify-items: start; }
  .finding-arrow { grid-column: 2; grid-row: 1 / 3; }
}
</style>
