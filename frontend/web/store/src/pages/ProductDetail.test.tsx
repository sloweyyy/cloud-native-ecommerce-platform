import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from '@services/httpClient';
import ProductDetail from './ProductDetail';

jest.mock('@tanstack/react-router', () => ({ useNavigate: () => jest.fn() }));

const NOT_FOUND = "The product you're looking for doesn't exist.";
const LOAD_FAILED = "We couldn't load this product. Please try again later.";

function renderPage() {
  const client = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  render(
    <QueryClientProvider client={client}>
      <ProductDetail productId="p1" />
    </QueryClientProvider>
  );
}

describe('ProductDetail', () => {
  let api: MockAdapter;
  let consoleError: jest.SpyInstance;

  beforeEach(() => {
    api = new MockAdapter(axiosClient);
    consoleError = jest.spyOn(console, 'error').mockImplementation(() => {
      // Keep the test output clean.
    });
  });

  afterEach(() => {
    api.restore();
    jest.restoreAllMocks();
  });

  it('says that the product does not exist on a 404', async () => {
    api.onGet(/GetProductById/).reply(404, { title: 'Not Found' });
    renderPage();

    expect(await screen.findByText(NOT_FOUND)).toBeInTheDocument();
    expect(screen.queryByText(/status code/)).not.toBeInTheDocument();
  });

  it.each([
    ['a server error', 500, {}],
    ['a response with a wrong shape', 200, { id: 'p1' }],
  ])(
    'shows a plain message on %s and logs the error',
    async (_, code, body) => {
      api.onGet(/GetProductById/).reply(code, body);
      renderPage();

      expect(await screen.findByText(LOAD_FAILED)).toBeInTheDocument();
      expect(
        screen.queryByText(/status code|Parsed response/)
      ).not.toBeInTheDocument();
      expect(consoleError).toHaveBeenCalledWith(
        'Failed to load product:',
        expect.any(Error)
      );
    }
  );

  it('shows a plain message when the network fails', async () => {
    api.onGet(/GetProductById/).networkError();
    renderPage();

    expect(await screen.findByText(LOAD_FAILED)).toBeInTheDocument();
    expect(screen.queryByText('Network Error')).not.toBeInTheDocument();
  });
});
