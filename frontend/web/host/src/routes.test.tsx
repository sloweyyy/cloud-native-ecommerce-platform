import React from 'react';
import { MemoryRouter, useLocation, useRoutes } from 'react-router';
import { render, screen } from '@testing-library/react';
import { AuthProvider } from '@ecommerce-platform/auth-provider';
import type {
  AuthSession,
  AuthSnapshot,
} from '@ecommerce-platform/auth-provider';

import { routes } from './routes';

jest.mock('./components/Layout', () => {
  const { Outlet } = jest.requireActual('react-router');
  return { __esModule: true, default: Outlet };
});
jest.mock('./microFe/MicroFrontendApp', () => ({
  __esModule: true,
  default: ({ appName }: { appName: string }) => <p>app: {appName}</p>,
}));

const user = {
  sub: 's1',
  username: 'jo',
  displayName: 'Jo',
  roles: ['customer'],
};

function Page() {
  const { pathname, state } = useLocation();
  return (
    <>
      {useRoutes(routes)}
      <p>at: {pathname}</p>
      <p>from: {state?.from}</p>
    </>
  );
}

function open(path: string, snapshot: Partial<AuthSnapshot>) {
  const value = { user: null, isLoading: false, error: null, ...snapshot };
  const session = {
    subscribe: () => () => undefined,
    getSnapshot: () => value,
  } as unknown as AuthSession;
  render(
    <MemoryRouter initialEntries={[path]}>
      <AuthProvider session={session}>
        <Page />
      </AuthProvider>
    </MemoryRouter>
  );
}

describe('routes', () => {
  it('opens the store for a guest', () => {
    open('/store', {});
    expect(screen.getByText('app: store')).toBeInTheDocument();
  });

  it.each(['/checkout?step=2', '/account/orders', '/admin'])(
    'sends a guest from %s to the sign-in and remembers the page',
    (path) => {
      open(path, {});
      expect(screen.queryByText(/^app:/)).not.toBeInTheDocument();
      expect(screen.getByText('at: /login')).toBeInTheDocument();
      expect(screen.getByText(`from: ${path}`)).toBeInTheDocument();
    }
  );

  it('waits for the silent sign-in before it decides', () => {
    open('/checkout', { isLoading: true });
    expect(screen.getByText('at: /checkout')).toBeInTheDocument();
    expect(screen.queryByText(/^app:/)).not.toBeInTheDocument();
  });

  it('opens the admin app for the admin role', () => {
    open('/admin', { user: { ...user, roles: ['admin'] } });
    expect(screen.getByText('app: admin')).toBeInTheDocument();
  });

  it.each([[['customer']], [['administrator']], [[]]])(
    'shows the no-access page for the roles %j',
    (roles) => {
      open('/admin/orders', { user: { ...user, roles } });
      expect(screen.getByText('No access')).toBeInTheDocument();
      expect(screen.queryByText(/^app:/)).not.toBeInTheDocument();
    }
  );
});
