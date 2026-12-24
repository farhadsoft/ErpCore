import { apiFetch } from '../auth/apiFetch'
import { getJson } from '../journal/api'
import { readProblem } from '../metadata/api'

/* The employee list. An employee is deactivated, never deleted, so there is no delete call. */

export type Employee = {
  id: string
  name: string
  warehouseId: string | null
  userId: string | null
  isActive: boolean
}

export type EmployeeInput = Omit<Employee, 'id'>

export const listEmployees = (signal: AbortSignal) => getJson<Employee[]>('/api/identity/employees', signal)

/** A new employee when `id` is null, otherwise a change of that one. */
export async function saveEmployee(id: string | null, input: EmployeeInput): Promise<void> {
  const response = await apiFetch(id === null ? '/api/identity/employees' : `/api/identity/employees/${id}`, {
    method: id === null ? 'POST' : 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
  })
  if (!response.ok) {
    throw await readProblem(response)
  }
}

/** The signed-in user's own record, made once with just a name. 409 when there is one already. */
export async function createOwnEmployee(name: string): Promise<Employee> {
  const response = await apiFetch('/api/identity/employees/own', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name }),
  })
  if (!response.ok) {
    throw await readProblem(response)
  }
  return (await response.json()) as Employee
}
