import type { ComponentType } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import MockAdapter from 'axios-mock-adapter';

import { Route as DashboardRoute } from '../../routes/index';
import { axiosClient } from '../../services/httpClient';
import OrdersManagement from './OrdersManagement';

jest.mock('@tanstack/react-router', () => ({
  createFileRoute: () => (options: unknown) => ({ options }),
  useNavigate: () => jest.fn(),
}));

const Dashboard = (
  DashboardRoute as unknown as { options: { component: ComponentType } }
).options.component;

// The fields of OrderResponse.cs.
const order = (id: number, price = 5) => ({
  id,
  userName: `sub-${id}`,
  totalPrice: price,
  firstName: 'Ann',
  lastName: 'Lee',
  emailAddress: 'ann@example.com',
  addressLine: null,
  country: null,
  state: null,
  zipCode: null,
  paymentMethod: null,
});

describe('orders of all customers', () => {
  let api: MockAdapter;
  let orders: ReturnType<typeof order>[];

  beforeEach(() => {
    window.matchMedia = ((query: string) => ({
      matches: false,
      media: query,
      addListener: jest.fn(),
      removeListener: jest.fn(),
      addEventListener: jest.fn(),
      removeEventListener: jest.fn(),
    })) as unknown as typeof window.matchMedia;
    const noStyle = document.createElement('div').style;
    jest.spyOn(window, 'getComputedStyle').mockReturnValue(noStyle);

    orders = Array.from({ length: 21 }, (_, i) => order(121 - i));
    api = new MockAdapter(axiosClient);
    api.onGet('Order').reply(({ params }) => {
      const { pageIndex, pageSize } = params;
      const start = pageIndex * pageSize;
      return [
        200,
        {
          items: orders.slice(start, start + pageSize),
          totalCount: orders.length,
          pageIndex,
          pageSize,
          totalPages: Math.ceil(orders.length / pageSize),
        },
      ];
    });
    api.onDelete(/^Order\/\d+$/).reply(({ url }) => {
      const id = Number(url?.split('/')[1]);
      orders = orders.filter((o) => o.id !== id);
      return [204];
    });
    api
      .onGet(/GetAllProducts/)
      .reply(200, { pageIndex: 1, pageSize: 1, count: 3, data: [] });
    api.onGet(/Activity/).reply(200, {
      items: [],
      totalCount: 0,
      pageIndex: 0,
      pageSize: 10,
      totalPages: 0,
    });
  });

  afterEach(() => {
    api.restore();
    jest.restoreAllMocks();
  });

  function renderPage(Page: ComponentType) {
    const client = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    return render(
      <QueryClientProvider client={client}>
        <Page />
      </QueryClientProvider>
    );
  }

  const orderRequests = () =>
    api.history.get.filter(({ url }) => url === 'Order').map((r) => r.params);

  async function deleteOrder(id: number) {
    fireEvent.click(await screen.findByLabelText(`Delete order ${id}`));
    fireEvent.click(await screen.findByText('Yes, Delete'));
  }

  it('loads one page at a time and counts all orders', async () => {
    renderPage(OrdersManagement as ComponentType);

    expect(await screen.findByText('#121')).toBeTruthy();
    expect(screen.getByText('21')).toBeTruthy();
    expect(screen.queryByText('#111')).toBeNull();
    expect(orderRequests()).toEqual([{ pageIndex: 0, pageSize: 10 }]);

    fireEvent.click(screen.getByTitle('2'));
    expect(await screen.findByText('#111')).toBeTruthy();
    expect(screen.queryByText('#121')).toBeNull();
    expect(orderRequests()).toEqual([
      { pageIndex: 0, pageSize: 10 },
      { pageIndex: 1, pageSize: 10 },
    ]);
  });

  it('shows nothing that the API does not send', async () => {
    renderPage(OrdersManagement as ComponentType);
    await screen.findByText('#121');

    for (const text of [/revenue/i, /average/i, /status/i, /pending/i]) {
      expect(screen.queryByText(text)).toBeNull();
    }
    expect(screen.queryByPlaceholderText(/search/i)).toBeNull();
  });

  it('does not call a customer without a name a guest', async () => {
    orders = [
      { ...order(1), firstName: null, lastName: null, emailAddress: null },
    ] as unknown as typeof orders;
    renderPage(OrdersManagement as ComponentType);

    expect(await screen.findByText('sub-1')).toBeTruthy();
    expect(screen.getByText('—')).toBeTruthy();
    expect(screen.queryByText('Guest')).toBeNull();
  });

  it('shows the delivery address when the API sends it', async () => {
    orders = [
      { ...order(1), addressLine: '1 Main Street', country: 'Vietnam' },
      order(2),
    ] as unknown as typeof orders;
    renderPage(OrdersManagement as ComponentType);

    expect(await screen.findByText('1 Main Street, Vietnam')).toBeTruthy();
    expect(screen.getAllByText('Ann Lee')).toHaveLength(2);
    expect(screen.getByText('Not given')).toBeTruthy();
  });

  it('loads the list again after a delete', async () => {
    renderPage(OrdersManagement as ComponentType);
    await deleteOrder(121);

    await waitFor(() => expect(screen.queryByText('#121')).toBeNull());
    expect(await screen.findByText('20')).toBeTruthy();
  });

  it('goes back a page when the last page becomes empty', async () => {
    renderPage(OrdersManagement as ComponentType);
    await screen.findByText('#121');
    fireEvent.click(screen.getByTitle('3'));
    await deleteOrder(101);

    expect(await screen.findByText('#102')).toBeTruthy();
    expect(orderRequests().at(-1)).toEqual({ pageIndex: 1, pageSize: 10 });
  });

  it('drops the selection when the page changes', async () => {
    renderPage(OrdersManagement as ComponentType);
    await screen.findByText('#121');
    fireEvent.click(screen.getAllByRole('checkbox')[1]);
    expect(screen.getByText('Delete Selected')).toBeTruthy();

    fireEvent.click(screen.getByTitle('2'));
    await screen.findByText('#111');
    expect(screen.queryByText('Delete Selected')).toBeNull();
  });

  it('says that access is missing after a 403', async () => {
    api.onGet('Order').reply(403);
    renderPage(OrdersManagement as ComponentType);

    expect(
      await screen.findByText('Your account does not have access to this data.')
    ).toBeTruthy();
    expect(screen.queryByText('Try again')).toBeNull();
    expect(orderRequests()).toHaveLength(1);
  });

  it('says why a delete failed', async () => {
    api.onDelete(/^Order\/\d+$/).reply(403);
    renderPage(OrdersManagement as ComponentType);
    await deleteOrder(121);

    expect(
      await screen.findByText(/1 of 1 order not deleted.*permission/)
    ).toBeTruthy();
    expect(screen.getByText('#121')).toBeTruthy();
  });

  it('counts all orders on the dashboard, without revenue or users', async () => {
    renderPage(Dashboard);

    expect(await screen.findByText('21')).toBeTruthy();
    expect(orderRequests()).toEqual([{ pageIndex: 0, pageSize: 10 }]);
    expect(screen.queryByText('Total Revenue')).toBeNull();
    expect(screen.queryByText('Active Users')).toBeNull();
  });
});
