import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from '../services/httpClient';
import CheckoutPage from './Checkout';

jest.mock('@tanstack/react-router', () => ({ useNavigate: () => jest.fn() }));
jest.mock('@ecommerce-platform/auth-provider', () => ({
  useAuth: () => ({ user: { id: 'u1', email: 'john@example.com' } }),
  getStoredToken: () => null,
  getStoredUser: () => null,
}));

const EMPTY = 'Your cart is empty';
const LOAD_FAILED = "We couldn't load your cart";

describe('CheckoutPage', () => {
  let api: MockAdapter;

  beforeEach(() => {
    // antd reads this, and jsdom does not have it.
    window.matchMedia = ((query: string) => ({
      matches: false,
      media: query,
      addListener: jest.fn(),
      removeListener: jest.fn(),
      addEventListener: jest.fn(),
      removeEventListener: jest.fn(),
    })) as unknown as typeof window.matchMedia;
    api = new MockAdapter(axiosClient);
    const client = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    api.onGet(/GetBasket/).reply(500);
    render(
      <QueryClientProvider client={client}>
        <CheckoutPage />
      </QueryClientProvider>
    );
  });

  afterEach(() => {
    api.restore();
  });

  it('shows an error and not an empty cart, and can try again', async () => {
    expect(await screen.findByText(LOAD_FAILED)).toBeTruthy();
    expect(screen.queryByText(EMPTY)).toBeNull();

    api.onGet(/GetBasket/).reply(200, { userName: 'john', items: [] });
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByText(EMPTY)).toBeTruthy();
    expect(screen.queryByText(LOAD_FAILED)).toBeNull();
  });
});
