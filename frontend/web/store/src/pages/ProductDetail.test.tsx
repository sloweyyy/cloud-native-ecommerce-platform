import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from '@services/httpClient';
import ProductDetail from './ProductDetail';

jest.mock('@tanstack/react-router', () => ({ useNavigate: () => jest.fn() }));

const mockAuth = {
  user: null as { sub: string } | null,
  isAuthenticated: false,
  login: jest.fn(),
};
jest.mock('@ecommerce-platform/auth-provider', () => ({
  attachAuth: jest.fn(),
  useAuth: () => mockAuth,
}));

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

const product = {
  id: 'p1',
  name: 'Lamp',
  summary: '',
  description: 'A lamp',
  imageFile: '',
  price: 10,
  brands: { id: 'b1', name: 'Brand' },
  types: { id: 't1', name: 'Type' },
};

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
    mockAuth.login.mockClear();
    jest.restoreAllMocks();
  });

  it('says that the product does not exist on a 404', async () => {
    api.onGet(/GetProductById/).reply(404, { title: 'Not Found' });
    renderPage();

    expect(await screen.findByText(NOT_FOUND)).toBeInTheDocument();
    expect(screen.queryByText(/status code/)).not.toBeInTheDocument();
  });

  it('shows a placeholder for a product without an image', async () => {
    api.onGet(/GetProductById/).reply(200, { ...product, imageFile: '' });
    renderPage();

    expect(await screen.findByText('No image available')).toBeInTheDocument();
    // React 19 reports an image with an empty address.
    expect(consoleError).not.toHaveBeenCalledWith(
      expect.stringContaining('An empty string'),
      expect.anything(),
      expect.anything()
    );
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

  describe('add to cart', () => {
    async function addToCart(
      items: object[] = [],
      answer: [number, object] = [200, { userName: 's1', items: [] }]
    ) {
      api.onGet(/GetProductById/).reply(200, product);
      api.onGet(/GetBasket/).reply(200, { userName: 's1', items });
      api.onPost(/CreateBasket/).reply(...answer);
      renderPage();
      const buttons = await screen.findAllByRole('button', {
        name: /add to cart/i,
      });
      fireEvent.click(buttons[0]);
    }

    const basketCalls = () =>
      api.history.filter(({ url }) => /Basket/.test(url ?? ''));

    it('sends a guest to the sign-in and calls no basket API', async () => {
      await addToCart();
      await waitFor(() => expect(mockAuth.login).toHaveBeenCalledTimes(1));
      expect(basketCalls()).toHaveLength(0);
    });

    it('adds no more than 100 of one product', async () => {
      mockAuth.user = { sub: 's1' };
      mockAuth.isAuthenticated = true;
      const inCart = { productId: 'p1', productName: 'Lamp', price: 10 };
      await addToCart([{ ...inCart, quantity: 100 }]);

      expect(
        await screen.findByText(
          'You can order at most 100 of one product. Your cart has 100.'
        )
      ).toBeInTheDocument();
      expect(basketCalls()).toHaveLength(1);
      const quantity = screen.getByRole('spinbutton');
      fireEvent.change(quantity, { target: { value: '250' } });
      fireEvent.blur(quantity);
      expect(quantity).toHaveValue('100');
    });

    it('says that the cart has too many products', async () => {
      mockAuth.user = { sub: 's1' };
      mockAuth.isAuthenticated = true;
      await addToCart([], [400, { code: 'too-many-products' }]);
      expect(
        await screen.findByText(
          'Your cart can have 50 different products. Remove one first.'
        )
      ).toBeInTheDocument();
    });

    it.each([
      ['p1', 'This product is no longer available.'],
      ['p2', /A product in your cart is no longer available/],
    ])('says that product %s is gone', async (id, text) => {
      mockAuth.user = { sub: 's1' };
      mockAuth.isAuthenticated = true;
      await addToCart(
        [],
        [400, { code: 'product-unavailable', productIds: [id] }]
      );
      expect(await screen.findByText(text)).toBeInTheDocument();
    });

    it('saves nothing when the cart cannot be loaded', async () => {
      mockAuth.user = { sub: 's1' };
      mockAuth.isAuthenticated = true;
      api.onGet(/GetProductById/).reply(200, product);
      api.onGet(/GetBasket/).reply(500);
      api.onPost(/CreateBasket/).reply(200, { userName: 's1', items: [] });
      renderPage();
      const buttons = await screen.findAllByRole('button', {
        name: /add to cart/i,
      });
      fireEvent.click(buttons[0]);

      const text = await screen.findByText(
        /added to cart!|couldn't load your cart/
      );
      expect(basketCalls().map(({ method }) => method)).toEqual(['get']);
      expect(text).toHaveTextContent("We couldn't load your cart");
    });

    it('saves the basket under the sub claim', async () => {
      mockAuth.user = { sub: 's1' };
      mockAuth.isAuthenticated = true;
      await addToCart();
      await waitFor(() => expect(basketCalls()).toHaveLength(2));
      expect(basketCalls()[0].url).toMatch(/GetBasket\/s1$/);
      // The API takes the name and the price from the catalog.
      expect(JSON.parse(basketCalls()[1].data)).toEqual({
        UserName: 's1',
        Items: [{ ProductId: 'p1', Quantity: 1 }],
      });
      expect(mockAuth.login).not.toHaveBeenCalled();
    });
  });
});
