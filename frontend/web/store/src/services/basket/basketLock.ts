/** The store and the checkout are different apps, so they share only the name. */
const LOCK_NAME = 'ecommerce:basket';

/**
 * Each save replaces the whole basket. This runs one basket request after
 * another, in all apps and tabs of the site. Without it, a slow save could put
 * the products back after an order, or overwrite a product that was just added.
 */
export async function withBasketLock<T>(
  run: () => Promise<T>,
  mode: LockMode = 'exclusive'
): Promise<T> {
  // Browsers offer locks only on HTTPS and localhost.
  return navigator.locks
    ? navigator.locks.request(LOCK_NAME, { mode }, run)
    : run();
}
