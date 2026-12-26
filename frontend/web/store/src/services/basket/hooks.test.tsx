import type { ReactNode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { renderHook } from '@testing-library/react';
import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from '@services/httpClient';
import { useAddToCart } from './hooks';

jest.mock('@ecommerce-platform/auth-provider', () => ({
  attachAuth: jest.fn(),
  useAuth: () => ({ user: { sub: 's1' } }),
}));

describe('useAddToCart', () => {
  it('keeps both products when the customer adds two quickly', async () => {
    let saved = [{ ProductId: 'p1', Quantity: 1 }];
    const answer = () => ({
      userName: 's1',
      items: saved.map(({ ProductId, Quantity }) => ({
        productId: ProductId,
        productName: ProductId,
        price: 5,
        quantity: Quantity,
      })),
    });
    const api = new MockAdapter(axiosClient, { delayResponse: 10 });
    api.onGet(/GetBasket/).reply(() => [200, answer()]);
    api.onPost(/CreateBasket/).reply(({ data }) => {
      saved = JSON.parse(data).Items;
      return [200, answer()];
    });

    const client = new QueryClient();
    const wrapper = ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={client}>{children}</QueryClientProvider>
    );
    const { result } = renderHook(() => useAddToCart(), { wrapper });
    await Promise.all([
      result.current.mutateAsync({ productId: 'p2', quantity: 1 }),
      result.current.mutateAsync({ productId: 'p1', quantity: 2 }),
    ]);

    expect(saved).toEqual([
      { ProductId: 'p1', Quantity: 3 },
      { ProductId: 'p2', Quantity: 1 },
    ]);
    api.restore();
  });
});
