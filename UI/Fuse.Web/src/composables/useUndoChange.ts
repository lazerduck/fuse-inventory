import { useQueryClient } from '@tanstack/vue-query'
import { Dialog, Notify } from 'quasar'
import { type ActivityFeedItem, AuditAction, EntityType } from 'api/client'
import { Permission } from 'permissions'
import { useFuseStore } from '../stores/FuseStore'
import { getErrorMessage } from '../utils/error'
import { useFuseClient } from './useFuseClient'
import { hasUnsavedChanges } from './useUnsavedChanges'

interface UndoTarget {
  permission: Permission
  created: AuditAction
  list: string
  detail?: string
}

const targets: Partial<Record<EntityType, UndoTarget>> = {
  [EntityType.Application]: { permission: Permission.ApplicationsUndo, created: AuditAction.ApplicationCreated, list: 'applications' },
  [EntityType.Account]: { permission: Permission.AccountsUndo, created: AuditAction.AccountCreated, list: 'accounts', detail: 'account' },
  [EntityType.Identity]: { permission: Permission.IdentitiesUndo, created: AuditAction.IdentityCreated, list: 'identities', detail: 'identity' },
  [EntityType.DataStore]: { permission: Permission.DataStoresUndo, created: AuditAction.DataStoreCreated, list: 'dataStores' }
}

export function useUndoChange(refresh: () => Promise<void>, onRemoved?: () => void) {
  const client = useFuseClient()
  const store = useFuseStore()
  const queries = useQueryClient()

  function canUndo(entityType?: EntityType) {
    const target = entityType && targets[entityType]
    return !!target && store.hasPermission(target.permission)
  }

  function confirmUndo(item: ActivityFeedItem) {
    const { versionId, entityId, entityType } = item
    const target = entityType && targets[entityType]
    if (!versionId || !entityId || !target || !item.canUndo || !canUndo(entityType)) return
    if (hasUnsavedChanges()) {
      Notify.create({ type: 'warning', message: 'Save or discard your unsaved changes before using Undo.' })
      return
    }

    const removesRecord = item.action === target.created
    const message = removesRecord
      ? 'Undoing creation removes the entire record, including all later changes. Continue?'
      : 'This restores the entire record to just before the selected change. All later changes to this record will be overwritten. Continue?'
    Dialog.create({ title: 'Confirm undo', message, cancel: true, persistent: true }).onOk(async () => {
      // Keep editing blocked until the restored record has replaced the cached one.
      const progress = Dialog.create({ title: 'Restoring record', progress: true, ok: false, persistent: true })
      try {
        await client.undoChange(versionId)
      } catch (err) {
        progress.hide()
        Notify.create({ type: 'negative', message: getErrorMessage(err, 'Failed to revert change') })
        return
      }

      try {
        const keys: string[][] = [[target.list]]
        if (target.detail) {
          const queryKey = [target.detail, entityId]
          if (removesRecord) queries.removeQueries({ queryKey })
          else keys.push(queryKey)
        }
        if (removesRecord) onRemoved?.()
        await Promise.all([
          ...keys.map(queryKey => queries.invalidateQueries({ queryKey }, { throwOnError: true })),
          ...(!removesRecord || !onRemoved ? [refresh()] : [])
        ])
        Notify.create({ type: 'positive', message: 'Change reverted successfully' })
      } catch {
        Notify.create({ type: 'warning', message: 'The change was reverted. Refresh the page before editing because the latest data could not be loaded.' })
      } finally {
        progress.hide()
      }
    })
  }

  return { canUndo, confirmUndo }
}
