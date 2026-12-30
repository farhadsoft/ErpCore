/* For tests of the app as a company that already sells sees it: sign-in opens the sales documents at once (decision 207). */
export function sellingCompany(userId = 'u-1', tenantId = 't-a') {
  localStorage.setItem(`erpcore.first-day.${tenantId}.${userId}`, JSON.stringify({ sold: true }))
}
