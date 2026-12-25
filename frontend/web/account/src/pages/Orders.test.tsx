import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, within } from '@testing-library/react';
import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from '../services/httpClient';
import OrdersPage from './Orders';

// The fields that the web apps use from OrderResponse.cs.
function createOrder(id: number, overrides = {}) {
  return {
    id,
    userName: 'john@example.com',
    totalPrice: 20.5,
    firstName: 'John',
    lastName: 'Doe',
    emailAddress: 'john@example.com',
    addressLine: null,
    country: null,
    state: null,
    zipCode: null,
    paymentMethod: null,
    ...overrides,
  };
}

const config = {
  appContext: { user: { id: 'u1', email: 'john@example.com' } },
} as unknown as Parameters<typeof OrdersPage>[0]['config'];

function renderPage() {
  const client = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  render(
    <QueryClientProvider client={client}>
      <OrdersPage config={config} />
    </QueryClientProvider>
  );
}

describe('OrdersPage', () => {
  let api: MockAdapter;

  beforeAll(() => {
    // antd reads this, and jsdom does not have it.
    window.matchMedia = ((query: string) => ({
      matches: false,
      media: query,
      addListener: jest.fn(),
      removeListener: jest.fn(),
      addEventListener: jest.fn(),
      removeEventListener: jest.fn(),
    })) as unknown as typeof window.matchMedia;
  });

  beforeEach(() => {
    api = new MockAdapter(axiosClient);
    jest.spyOn(console, 'log').mockImplementation(() => undefined);
  });

  afterEach(() => {
    api.restore();
    jest.restoreAllMocks();
  });

  it('shows the orders from the plain array that the API sends', async () => {
    api.onGet(/Order\/john/).reply(200, [createOrder(7)]);
    renderPage();

    const row = (await screen.findByText('#7')).closest('tr') as HTMLElement;
    expect(within(row).getByText('$20.50')).toBeTruthy();
    expect(screen.queryByText('No orders found')).toBeNull();
  });

  it('does not invent a date, item count or status', async () => {
    api.onGet(/Order\/john/).reply(200, [createOrder(7)]);
    renderPage();

    const row = (await screen.findByText('#7')).closest('tr') as HTMLElement;
    expect(within(row).getAllByText('N/A')).toHaveLength(3);
    expect(within(row).queryByText('PENDING')).toBeNull();
  });

  it('shows an order without a total', async () => {
    api
      .onGet(/Order\/john/)
      .reply(200, [createOrder(7), createOrder(8, { totalPrice: null })]);
    renderPage();

    expect(await screen.findByText('#7')).toBeTruthy();
    expect(screen.getByText('#8')).toBeTruthy();
  });

  it('splits the full list into pages of 10', async () => {
    const orders = Array.from({ length: 11 }, (_, i) => createOrder(i + 1));
    api.onGet(/Order\/john/).reply(200, orders);
    renderPage();

    expect(await screen.findByText('#10')).toBeTruthy();
    expect(screen.queryByText('#11')).toBeNull();
    expect(screen.getByTitle('2')).toBeTruthy();
  });

  it('shows the empty text when there are no orders', async () => {
    api.onGet(/Order\/john/).reply(200, []);
    renderPage();

    expect(await screen.findByText('No orders found')).toBeTruthy();
  });

  it('shows an error when the request fails, and can try again', async () => {
    api.onGet(/Order\/john/).reply(500);
    renderPage();

    expect(
      await screen.findByText("We couldn't load your orders")
    ).toBeTruthy();
    expect(screen.queryByText('No orders found')).toBeNull();

    api.onGet(/Order\/john/).reply(200, [createOrder(7)]);
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByText('#7')).toBeTruthy();
    expect(screen.queryByText("We couldn't load your orders")).toBeNull();
  });

  // The API cannot return one order, so there is no details page.
  it('does not link to a details page', async () => {
    api.onGet(/Order\/john/).reply(200, [createOrder(7)]);
    renderPage();

    expect(await screen.findByText('#7')).toBeTruthy();
    expect(screen.queryByText('View Details')).toBeNull();
  });

  it('does not print the orders or the user', async () => {
    api.onGet(/Order\/john/).reply(200, [createOrder(7)]);
    renderPage();

    expect(await screen.findByText('#7')).toBeTruthy();
    expect(console.log).not.toHaveBeenCalled();
  });
});
