import type { Page } from '@playwright/test';

/** Collects the scripts that a page asks for from any host except localhost. */
export function watchOutsideScripts(page: Page) {
  const urls: string[] = [];
  page.on('request', (request) => {
    if (
      request.resourceType() === 'script' &&
      new URL(request.url()).hostname !== 'localhost'
    ) {
      urls.push(request.url());
    }
  });
  return urls;
}
