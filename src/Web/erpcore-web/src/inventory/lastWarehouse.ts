/*
 * The warehouse last chosen on this phone, for each signed-in user and company, as the employee's name is (ERPCO-946).
 * Sign-out and a company switch forget it. Where storage is blocked or full the field starts empty, as with nothing chosen.
 */

const KEY = 'erpcore.warehouse.'

export function lastWarehouse(owner: string): string {
  try {
    return localStorage.getItem(KEY + owner) ?? ''
  } catch {
    return ''
  }
}

export function rememberWarehouse(owner: string, id: string): void {
  try {
    localStorage.setItem(KEY + owner, id)
  } catch {
    // Nothing to keep it in.
  }
}

export function forgetWarehouses(): void {
  try {
    for (let index = localStorage.length - 1; index >= 0; index--) {
      const key = localStorage.key(index)
      if (key?.startsWith(KEY)) localStorage.removeItem(key)
    }
  } catch {
    // Nothing was stored there either.
  }
}
