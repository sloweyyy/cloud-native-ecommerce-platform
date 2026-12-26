import type { ComponentType } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import MockAdapter from 'axios-mock-adapter';

import { Route as DashboardRoute } from '../routes/index';
import { axiosClient } from '../services/httpClient';
import ActivitiesManagement from './Activities/ActivitiesManagement';
import BrandsTypesManagement from './BrandsTypes/BrandsTypesManagement';
import OrdersManagement from './Orders/OrdersManagement';
import ProductsManagement from './Products/ProductsManagement';

jest.mock('@tanstack/react-router', () => ({
  createFileRoute: () => (options: unknown) => ({ options }),
  useNavigate: () => jest.fn(),
}));
jest.mock('@ecommerce-platform/auth-provider', () => ({
  attachAuth: jest.fn(),
  useAuth: () => ({ user: { sub: 's1' } }),
}));

// These parts do not depend on the failed request and are slow to render.
jest.mock('../components/Activities/ActivitiesHeader', () => () => null);
jest.mock('../components/Activities/ActivitiesFilters', () => () => null);
jest.mock('../components/Activities/ActivityDetailModal', () => () => null);
jest.mock('../components/Activities/ExportModal', () => () => null);

const Dashboard = (
  DashboardRoute as unknown as { options: { component: ComponentType } }
).options.component;

const emptyPage = { pageIndex: 0, pageSize: 10, totalCount: 0, totalPages: 0 };

function renderPage(Page: ComponentType) {
  const client = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  render(
    <QueryClientProvider client={client}>
      <Page />
    </QueryClientProvider>
  );
}

describe('admin pages when a request fails', () => {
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
    // jsdom reads every antd style sheet on each call, which is slow and noisy.
    const noStyle = document.createElement('div').style;
    jest.spyOn(window, 'getComputedStyle').mockReturnValue(noStyle);
    api = new MockAdapter(axiosClient);
    api.onAny().reply(500);
  });

  afterEach(() => {
    api.restore();
    jest.restoreAllMocks();
  });

  function answerWithEmptyLists() {
    api.reset();
    api
      .onGet(/GetAllProducts/)
      .reply(200, { pageIndex: 1, pageSize: 10, count: 0, data: [] });
    api.onGet(/Activity/).reply(200, { ...emptyPage, items: [] });
    api.onGet('Order').reply(200, { ...emptyPage, items: [] });
    api.onGet().reply(200, []);
  }

  it.each([
    ['orders', OrdersManagement, 'No orders found'],
    ['products', ProductsManagement, 'No products found'],
    ['brands', BrandsTypesManagement, 'No brands yet'],
    ['activities', ActivitiesManagement, 'No activities found'],
  ])('shows an error for %s and can try again', async (name, Page, empty) => {
    renderPage(Page as ComponentType);

    expect(
      await screen.findByText(`We couldn't load the ${name}`)
    ).toBeTruthy();
    expect(screen.queryByText(empty)).toBeNull();

    answerWithEmptyLists();
    fireEvent.click(screen.getByText('Try again'));
    expect(await screen.findByText(empty)).toBeTruthy();
    expect(screen.queryByText(`We couldn't load the ${name}`)).toBeNull();
  });

  it('says on the dashboard that data is missing and can try again', async () => {
    renderPage(Dashboard);

    const text = "We couldn't load all dashboard data";
    expect(await screen.findByText(text)).toBeTruthy();
    expect(screen.queryByText('No recent activities')).toBeNull();

    answerWithEmptyLists();
    fireEvent.click(screen.getByText('Try again'));
    expect(await screen.findByText('No recent activities')).toBeTruthy();
    expect(screen.queryByText(text)).toBeNull();
  });
});
