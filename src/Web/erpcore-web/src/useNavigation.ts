import { useMemo } from 'react'
import { useAuth } from './auth/AuthProvider'
import { isCashier, menuOf, visibleNavigation, type Menu } from './navigation'

/** The menu of the signed-in member: what every reader of the navigation tree takes (AC2-15). */
export function useNavigation(): Menu {
  const { user } = useAuth()
  return useMemo(() => menuOf(visibleNavigation(user), isCashier(user)), [user])
}
