<template>
  <q-chip
    dense
    class="tag-chip"
    :size="size === 'sm' || size === 'xs' ? '12px' : size"
  >
    <span class="tag-dot" :class="'bg-' + chipColor" aria-hidden="true" />{{ label }}
  </q-chip>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { TagColor } from 'api/client'

interface Props {
  label: string
  color?: TagColor
  size?: 'xs' | 'sm' | 'md' | 'lg' | 'xl'
}

const props = withDefaults(defineProps<Props>(), {
  color: undefined,
  size: 'sm'
})

const chipColor = computed(() => {
  switch (props.color) {
    case TagColor.Red:
      return 'red-6'
    case TagColor.Green:
      return 'green-6'
    case TagColor.Blue:
      return 'blue-6'
    case TagColor.Yellow:
      return 'yellow-7'
    case TagColor.Purple:
      return 'purple-5'
    case TagColor.Orange:
      return 'orange-6'
    case TagColor.Teal:
      return 'teal-5'
    case TagColor.Gray:
    default:
      return 'grey-7'
  }
})
</script>

<style scoped>
.tag-chip { background: var(--fuse-card-bg); color: var(--fuse-text); border: 1px solid var(--fuse-panel-border); height: auto; min-height: 24px; }
.tag-chip :deep(.q-chip__content) { white-space: normal; overflow-wrap: anywhere; }
.tag-dot { width: 9px; height: 9px; margin-right: 6px; border-radius: 50%; flex-shrink: 0; box-shadow: inset 0 0 0 1px #0002; }
</style>
