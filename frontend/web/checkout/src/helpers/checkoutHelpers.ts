/**
 * Helper functions for checkout page
 */

/**
 * Handle navigation to store page
 *
 * @param config - App config with navigation handler
 */
export function handleNavigateToStore(config?: {
  onNavigate?: (path: string) => void;
}): void {
  if (config?.onNavigate) {
    config.onNavigate('/store');
  } else {
    window.location.href = '/store';
  }
}
