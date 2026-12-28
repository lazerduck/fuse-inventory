<template>
  <section aria-label="Connection path" class="path">
    <div role="status" class="intro">
      <template v-if="!targetKey">
        <h2>How is {{ start.name }} connected?</h2>
        <p>Choose a second resource to follow a path through the inventory you can see.</p>
      </template>
      <template v-else-if="!end || targetKey === start.key">
        <h2>Choose another resource</h2>
        <p>The destination must be a different record that you can access.</p>
      </template>
      <template v-else-if="!steps.length">
        <h2>No visible path</h2>
        <p>No documented chain connects these records within your access. Other relationships may exist.</p>
      </template>
      <template v-else>
        <h2>Shortest visible path <span>{{ steps.length }} {{ steps.length === 1 ? 'link' : 'links' }}</span></h2>
        <p>Arrows show documented relationships. A shared host or owner alone doesn’t establish direct traffic.</p>
      </template>
    </div>
    <ol v-if="steps.length">
      <li v-for="({ resource, edge }, i) in nodes" :key="resource.key">
        <div class="edge" v-if="edge">
          <q-icon :name="edge.incoming ? 'north' : 'south'" size="18px" />
          <span class="sr-only">{{ edge.incoming ? resource.name : nodes[i - 1]?.resource.name }}</span>
          <strong>{{ edge.caption }}</strong>
          <span class="sr-only">{{ edge.incoming ? nodes[i - 1]?.resource.name : resource.name }}</span>
          <span v-if="edge.description">{{ edge.description }}</span>
        </div>
        <button type="button" class="stop" :aria-label="'Explore ' + resource.name + ' from path'" @click="emit('open', resource.key!)">
          <span class="symbol"><q-icon :name="resourceStyle[resource.kind!][1]" size="20px" /></span>
          <span class="record"><strong>{{ resource.name }}</strong>
            <span>{{ [resourceStyle[resource.kind!][0], index.context(resource), resource.owner].filter(Boolean).join(' · ') }}</span>
          </span>
          <q-icon name="chevron_right" size="20px" />
        </button>
      </li>
    </ol>
  </section>
</template>
<script setup lang="ts">
import { computed } from 'vue'
import type { RelationshipResource } from 'api/client'
import { connectionPath, resourceStyle, type RelationshipIndex } from '../../utils/relationships'

const props = defineProps<{ start: RelationshipResource; targetKey: string; index: RelationshipIndex }>()
const emit = defineEmits<{ open: [key: string] }>()
const end = computed(() => props.index.nodes.get(props.targetKey))
const steps = computed(() => connectionPath(props.index, props.start.key!, props.targetKey))
const nodes = computed(() => [{ resource: props.start, edge: undefined }, ...steps.value.map(edge => ({ resource: edge.resource, edge }))])
</script>

<style scoped>
.path {
  background: color-mix(in srgb, var(--fuse-card-bg) 55%, var(--fuse-page-bg));
  background-image: radial-gradient(var(--fuse-panel-border) .85px, transparent .85px);
  background-size: 17px 17px;
  border-radius: 0 0 12px 12px;
  padding: clamp(1rem, 3cqw, 2rem);
}
.intro, ol { max-width: 47rem; margin-inline: auto; }
h2 { margin: 0 0 .4rem; font-size: 1.14rem; line-height: 1.4; font-weight: 650; letter-spacing: -.01em; }
h2 span { font-size: .78rem; color: var(--q-primary); background: var(--fuse-accent-soft); padding: .22rem .6rem; border-radius: 1rem; margin-left: .35rem; }
p, .edge, .record span { font-size: .84rem; line-height: 1.45; color: var(--fuse-text-muted); margin: 0; }
ol { padding: 0; list-style: none; margin-block: 1.3rem 0; }
.edge { display: flex; align-items: center; flex-wrap: wrap; gap: .2rem .7rem; padding: .75rem 1rem .75rem 4.25rem; position: relative; }
.edge strong { color: var(--q-primary); font-weight: 600; }
.edge::before { content: ''; position: absolute; inset: 0 auto 0 2.1rem; width: 1px; background: var(--line); }
.edge .q-icon { position: absolute; left: calc(2.1rem - 11px); width: 22px; height: 22px; background: var(--fuse-card-bg); color: var(--q-primary); border-radius: 50%; }
.sr-only { clip-path: inset(50%); position: absolute; width: 1px; height: 1px; overflow: hidden; }
.stop {
  display: flex; align-items: center; width: 100%; gap: .9rem; padding: .75rem 1rem; text-align: left; font: inherit;
  background: var(--fuse-card-bg); color: var(--fuse-text); border: 1px solid var(--fuse-panel-border); border-radius: 11px;
  cursor: pointer;
}
li:first-child .stop, li:last-child .stop { border-color: var(--line); }
.symbol { display: grid; place-items: center; width: 2.2rem; height: 2.2rem; border-radius: 9px; background: var(--fuse-panel-bg); color: var(--fuse-text-muted); flex-shrink: 0; }
li:first-child .symbol, li:last-child .symbol { background: var(--fuse-accent-soft); color: var(--q-primary); }
.path li .stop:hover, .path li .stop:focus-visible { border-color: var(--q-primary); box-shadow: var(--fuse-shadow-1); }
.record { display: grid; gap: .15rem; flex: auto; min-width: 0; }
.record strong { font-weight: 620; font-size: .95rem; }
</style>
