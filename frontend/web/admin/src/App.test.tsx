import { render, screen } from '@testing-library/react';
import type { AuthSession } from '@ecommerce-platform/auth-provider';

import App from './App';

jest.mock('./routeTree.gen', () => ({ routeTree: {} }));
jest.mock('@tanstack/react-router', () => ({
  createRouter: () => ({ history: { destroy: () => undefined } }),
  RouterProvider: () => <p>admin pages</p>,
}));

function open(roles?: string[]) {
  const snapshot = {
    user: roles && { sub: 's1', username: 'jo', displayName: 'Jo', roles },
    isLoading: false,
    error: null,
  };
  const authSession = {
    subscribe: () => () => undefined,
    getSnapshot: () => snapshot,
  } as unknown as AuthSession;
  render(<App config={{ appContext: { authSession } }} />);
}

describe('admin App', () => {
  it('opens for the admin role', () => {
    open(['customer', 'admin']);
    expect(screen.getByText('admin pages')).toBeTruthy();
  });

  it.each([[['customer']], [[]], [undefined]])(
    'shows the no-access page for the roles %j',
    (roles) => {
      open(roles);
      expect(screen.getByText('No access')).toBeTruthy();
      expect(screen.queryByText('admin pages')).toBeNull();
    }
  );

  it('shows the no-access page without the host', () => {
    render(<App />);
    expect(screen.getByText('No access')).toBeTruthy();
  });
});
