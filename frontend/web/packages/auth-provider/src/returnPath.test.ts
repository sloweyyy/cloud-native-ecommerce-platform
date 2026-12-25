import { toSafeReturnPath } from './returnPath';

describe('toSafeReturnPath', () => {
  it.each([
    '/',
    '/store/product/1?a=b#c',
    '/checkout',
    '/account/orders?x=//y',
  ])('keeps the path %s of this app', (path) => {
    expect(toSafeReturnPath(path)).toBe(path);
  });

  it.each([
    'https://evil.example/a',
    '//evil.example',
    '///evil.example',
    '/\\evil.example',
    '/\t/evil.example',
    '/.//evil.example',
    '/a/..//evil.example',
    'javascript:alert(1)',
    'evil.example',
    '',
    '/login',
    '/auth/callback?code=x',
    undefined,
    null,
    { path: '/store' },
  ])('replaces %p with the home page', (value) => {
    expect(toSafeReturnPath(value)).toBe('/');
  });
});
