/** The test user `u-1` with an employee record of their own: without one a document form asks for their name first (ERPCO-548). */
export const OWN_EMPLOYEES = [{ id: 'e-1', name: 'Aysel Məmmədova', warehouseId: null, userId: 'u-1', isActive: true }]

export const isEmployeeList = (input: RequestInfo | URL) => String(input).endsWith('/api/identity/employees')
