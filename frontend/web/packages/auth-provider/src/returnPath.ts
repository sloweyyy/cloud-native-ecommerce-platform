const NOT_ALLOWED = ['/login', '/auth/callback'];

/**
 * Returns a path in this app, or "/" for anything else. The value can come from
 * a URL, so it must never lead to another site.
 */
export function toSafeReturnPath(value: unknown): string {
  if (typeof value !== 'string' || !value.startsWith('/')) {
    return '/';
  }

  let url: URL;
  try {
    url = new URL(value, window.location.origin);
  } catch {
    return '/';
  }

  // "/.//evil.example" stays on this origin, but its path is "//evil.example".
  if (
    url.origin !== window.location.origin ||
    url.pathname.startsWith('//') ||
    NOT_ALLOWED.includes(url.pathname)
  ) {
    return '/';
  }
  return url.pathname + url.search + url.hash;
}
