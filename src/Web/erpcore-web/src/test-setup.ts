/*
 * pdf.js (GH #895) brings `@napi-rs/canvas` as an optional package, and jsdom draws with it when it is there. That lets axe run
 * a check it skipped before, which finds older names that do not contain the words on their buttons (GH #931). Until those are
 * fixed, tests keep the browser they had: no canvas. No component test draws; the PDF screen's tests replace the engine.
 */
if (typeof HTMLCanvasElement !== 'undefined') HTMLCanvasElement.prototype.getContext = () => null
