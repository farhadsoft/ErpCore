# ErpCore Plugin Exception

## Additional permission under GNU AGPLv3 section 7

ErpCore is licensed under the GNU Affero General Public License, version 3 ([LICENSE](LICENSE)). As an additional permission under section 7 of the AGPLv3, the copyright holders of ErpCore give you permission to convey a **Plugin** under terms of your choice, including proprietary terms, and to combine ErpCore with Plugins and convey the resulting combination, provided the conditions below are met. A Plugin's source is not part of ErpCore's Corresponding Source. ErpCore itself stays under the AGPLv3, and you must still provide its source as the AGPLv3 requires.

### Definitions

- **Contracts**: the public interfaces and data types in the `ErpCore.Contracts` assembly (namespaces `ErpCore.Contracts.V<n>`), and the `ErpCore.SharedKernel` types that those interfaces expose in their signatures.
- **Plugin**: a separate work, loaded by ErpCore from the `plugins` folder, that implements one or more interfaces of the Contracts and interacts with ErpCore only through the Contracts.

### Conditions

1. **Contracts only.** The Plugin does not reference, link against, copy, subclass or reflect into any other ErpCore assembly, including any `ErpCore.Modules.*` implementation assembly, `ErpCore.Infrastructure` and `ErpCore.Api` (the one exception is the `ErpCore.SharedKernel` assembly, from which the Plugin may use only the types that are part of the Contracts), and does not read or write ErpCore database schemas directly. A work that does so is a modified version of ErpCore and stays under the AGPLv3.
2. **No modification of ErpCore.** The permission covers the Plugin and its combination with ErpCore, and no changes to ErpCore. If you modify ErpCore itself (including the Contracts), those modifications remain under the AGPLv3.
3. **Notices.** You keep the copyright, license and attribution notices of ErpCore and of the Contracts in any copy of them that you convey.
4. **No false affiliation.** You do not present the Plugin as part of ErpCore or as endorsed by its copyright holders without written permission.

### Scope

The permission applies to the Contracts as published in this repository. It is not a patent or trademark license. Apart from the permission above, unmodified AGPLv3 terms apply to everything outside the Plugin definition above.

If you convey a modified version of ErpCore, you may extend this exception to your version or remove it. If you remove it, delete this section from your version, as AGPLv3 section 7 allows.
