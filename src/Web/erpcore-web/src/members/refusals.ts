import type { MessageKey } from '../i18n/locale'

/** The refusals the screen says in the user's language, for every command on users. `{email}` is the address it was for. */
export const REFUSALS: Partial<Record<string, MessageKey>> = {
  'identity.invalid_email': 'members.error.invalidEmail',
  'identity.member_exists': 'members.error.memberExists',
  'identity.invitation_pending': 'members.error.pending',
  'identity.invitation_not_pending': 'members.error.notPending',
  'identity.cannot_grant_unheld_permission': 'members.error.cannotGrant',
  'identity.cannot_manage_higher_member': 'members.error.higherMember',
  'identity.cannot_change_own_roles': 'members.error.ownRoles',
  'identity.cannot_disable_self': 'members.error.disableSelf',
  'identity.last_admin': 'members.error.lastAdmin',
  'identity.member_not_found': 'members.error.memberGone',
  'identity.role_not_found': 'members.error.roleGone',
  'identity.invitation_revoked': 'members.error.invitationRevoked',
  'identity.warehouse_not_found': 'members.scope.gone',
  'identity.member_has_full_access': 'members.scope.admin',
  'identity.cannot_change_own_scope': 'members.scope.own',
  'identity.cannot_change_own_selling_limit': 'members.limit.own',
  'identity.cannot_reset_own_password': 'members.password.error.own',
  'identity.worker_password_not_allowed': 'members.password.error.notAllowed',
  'identity.member_disabled': 'members.password.error.disabled',
  'identity.member_changed': 'members.password.error.changed',
}
