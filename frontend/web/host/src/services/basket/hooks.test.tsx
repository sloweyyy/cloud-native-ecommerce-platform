import React from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { renderHook, waitFor } from '@testing-library/react';
import { useAuth } from '@ecommerce-platform/auth-provider';
import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from '../httpClient';
import { useBasket } from './hooks';

jest.mock('@ecommerce-platform/auth-provider', () => ({
  attachAuth: jest.fn(),
  useAuth: jest.fn(),
}));

function renderBasket(user: unknown) {
  (useAuth as jest.Mock).mockReturnValue({ user });
  const client = new QueryClient();
  return renderHook(() => useBasket(), {
    wrapper: ({ children }) => (
      <QueryClientProvider client={client}>{children}</QueryClientProvider>
    ),
  });
}

describe('useBasket', () => {
  let api: MockAdapter;

  beforeEach(() => {
    api = new MockAdapter(axiosClient);
    api.onGet().reply(200, { userName: 's1', items: [] });
  });

  afterEach(() => api.restore());

  it('asks for the basket by the sub claim, not by the email', async () => {
    const { result } = renderBasket({ sub: 's1', email: 'jo@example.com' });
    await waitFor(() => expect(result.current.basket).not.toBeNull());
    expect(api.history.map(({ url }) => url)).toEqual([
      expect.stringMatching(/\/GetBasket\/s1$/),
    ]);
  });

  it('sends no request for a guest', async () => {
    const { result } = renderBasket(null);
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(api.history).toHaveLength(0);
    expect(result.current.isLoading).toBe(false);
    expect(result.current.itemCount).toBe(0);
  });
});
