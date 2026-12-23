import { describe, expect, it } from 'vitest'
import { recordWritePermission } from './writePermission'

describe('the right that adding a record asks for (GH #919)', () => {
  it("is the owning module's for a module's records, the metadata one for the company's own", () => {
    expect(recordWritePermission('product')).toBe('catalog.write')
    expect(recordWritePermission('customer')).toBe('parties.write')
    expect(recordWritePermission('supplier')).toBe('parties.write')
    expect(recordWritePermission('vehicle')).toBe('metadata.records.write')
    // Not a key of the lookup's own prototype.
    expect(recordWritePermission('constructor')).toBe('metadata.records.write')
  })
})
