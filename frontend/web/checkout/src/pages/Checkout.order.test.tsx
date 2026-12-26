import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from '../services/httpClient';
import CheckoutPage from './Checkout';

const mockNavigate = jest.fn();
jest.mock('@tanstack/react-router', () => ({
  useNavigate: () => mockNavigate,
}));
jest.mock('@ecommerce-platform/auth-provider', () => ({
  useAuth: () => ({
    user: {
      sub: 's1',
      email: 'john@example.com',
      firstName: 'John',
      lastName: 'Doe',
    },
  }),
  attachAuth: jest.fn(),
}));

const LAMP = 'AAAAAAAAAAAAAAAAAAAAAAA1';
const item = (productId: string, productName: string, price: number) => ({
  productId,
  productName,
  price,
  originalPrice: price,
  discountAmount: 0,
  quantity: 2,
  imageFile: '',
});

describe('placing an order', () => {
  let api: MockAdapter;
  let items: ReturnType<typeof item>[];
  /** Answers of the checkout, in this order. Then it accepts the order. */
  let answers: (() => [number, unknown])[];
  const user = userEvent.setup({ delay: null });

  beforeEach(() => {
    window.matchMedia = ((query: string) => ({
      matches: false,
      media: query,
      addListener: jest.fn(),
      removeListener: jest.fn(),
      addEventListener: jest.fn(),
      removeEventListener: jest.fn(),
    })) as unknown as typeof window.matchMedia;
    Element.prototype.scrollIntoView = jest.fn();
    const noStyle = document.createElement('div').style;
    jest.spyOn(window, 'getComputedStyle').mockReturnValue(noStyle);
    mockNavigate.mockClear();
    window.localStorage.clear();
    window.sessionStorage.clear();

    items = [item(LAMP, 'Lamp', 10), item('p2', 'Chair', 5)];
    api = new MockAdapter(axiosClient);
    api
      .onGet(/GetBasket\/s1$/)
      .reply(() => [200, { userName: 's1', items: [...items] }]);
    api.onPost(/CreateBasket$/).reply(({ data }) => {
      const sent = JSON.parse(data).Items as {
        ProductId: string;
        Quantity: number;
      }[];
      items = sent.map(({ ProductId, Quantity }) => ({
        ...(items.find((i) => i.productId === ProductId) as (typeof items)[0]),
        quantity: Quantity,
      }));
      return [200, { userName: 's1', items: [...items] }];
    });
    answers = [];
    api.onPost('/Basket/Checkout').reply(() => answers.shift()?.() ?? [202]);
  });

  afterEach(() => {
    api.restore();
    jest.restoreAllMocks();
  });

  async function openPage() {
    const client = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    render(
      <QueryClientProvider client={client}>
        <CheckoutPage />
      </QueryClientProvider>
    );
    await screen.findByLabelText('First name');
  }

  const field = (label: string) =>
    screen.getByLabelText(label) as HTMLInputElement;
  const button = () =>
    screen.getByRole('button', { name: /Place Order/ }) as HTMLButtonElement;
  const orders = () =>
    api.history.post
      .filter(({ url }) => url === '/Basket/Checkout')
      .map(({ data }) => JSON.parse(data));

  async function fillAddress() {
    await user.type(field('Address'), ' 1 Main Street ');
    await user.type(field('Country'), 'Vietnam');
    await user.type(field('Postal code'), '700000');
  }

  it('fills name and email from the sign-in, and lets browsers fill the rest', async () => {
    await openPage();

    const fields = [
      ['First name', 'given-name', 'John'],
      ['Last name', 'family-name', 'Doe'],
      ['Email', 'email', 'john@example.com'],
      ['Address', 'street-address', ''],
      ['Country', 'country-name', ''],
      ['State or region (optional)', 'address-level1', ''],
      ['Postal code', 'postal-code', ''],
    ];
    for (const [label, autoComplete, value] of fields) {
      expect(field(label).autocomplete).toBe(autoComplete);
      expect(field(label).value).toBe(value);
    }
    expect(screen.queryByLabelText(/card number|cvv|expir/i)).toBeNull();
  });

  it('sends the details that the customer changed, and nothing else', async () => {
    await openPage();
    await user.clear(field('First name'));
    await user.type(field('First name'), 'Ann');
    await fillAddress();
    await user.click(button());

    await waitFor(() => expect(mockNavigate).toHaveBeenCalled());
    // The API rejects a request without a state, so an empty one is sent.
    expect(orders()).toEqual([
      {
        firstName: 'Ann',
        lastName: 'Doe',
        emailAddress: 'john@example.com',
        addressLine: '1 Main Street',
        country: 'Vietnam',
        state: '',
        zipCode: '700000',
        paymentMethod: 0,
      },
    ]);
  });

  it('writes the details to no storage and no log', async () => {
    const logs = (['log', 'info', 'warn', 'error', 'debug'] as const).map(
      (name) => jest.spyOn(console, name).mockImplementation(() => undefined)
    );
    answers.push(() => [500, {}]);
    await openPage();
    await fillAddress();
    await user.click(button());
    await screen.findByText(/We don't know if your order was placed/);
    await user.click(button());
    await waitFor(() => expect(mockNavigate).toHaveBeenCalled());

    const written = JSON.stringify([
      { ...window.localStorage },
      { ...window.sessionStorage },
      logs.map((log) => log.mock.calls.map((call) => call.map(String))),
    ]);
    expect(written).not.toMatch(/Main Street|700000|john@example/);
  });

  it('shows what is missing at each field and sends nothing', async () => {
    await openPage();
    await user.clear(field('First name'));
    await user.type(field('First name'), '   ');
    await user.clear(field('Email'));
    await user.type(field('Email'), 'john@');
    await user.click(button());

    expect(await screen.findByText('First name is required.')).toBeTruthy();
    for (const text of [
      'Email is not a valid email address.',
      'Address is required.',
      'Country is required.',
      'Postal code is required.',
    ]) {
      expect(await screen.findByText(text)).toBeTruthy();
    }
    expect(screen.queryByText(/State.*is required/)).toBeNull();
    const input = field('Address');
    expect(input.getAttribute('aria-invalid')).toBe('true');
    const errorId = input.getAttribute('aria-describedby') as string;
    expect(document.getElementById(errorId)?.textContent).toContain(
      'Address is required.'
    );
    expect(orders()).toHaveLength(0);
  });

  it('shows the errors of the API at the fields', async () => {
    answers.push(() => [
      400,
      {
        title: 'One or more validation errors occurred.',
        errors: {
          LastName: ['Last Name is required.'],
          UserName: ['User Name must not exceed 70 characters.'],
        },
      },
    ]);
    await openPage();
    await fillAddress();
    await user.click(button());

    expect(await screen.findByText('Last Name is required.')).toBeTruthy();
    expect(field('Last name').getAttribute('aria-invalid')).toBe('true');
    // No field has this one, so it is next to the button.
    expect(screen.getByText(/must not exceed 70 characters/)).toBeTruthy();
    await waitFor(() =>
      expect(document.activeElement).toBe(field('Last name'))
    );
    expect(field('Address').value).toBe(' 1 Main Street ');
  });

  it('sends one order for many clicks', async () => {
    let answer: (value: [number]) => void = () => undefined;
    api
      .onPost('/Basket/Checkout')
      .reply(() => new Promise((resolve) => (answer = resolve)));
    await openPage();
    await fillAddress();
    fireEvent.click(button());
    fireEvent.click(button());
    fireEvent.submit(field('Address').form as HTMLFormElement);
    await waitFor(() => expect(orders()).toHaveLength(1));
    fireEvent.click(button());
    fireEvent.submit(field('Address').form as HTMLFormElement);

    answer([202]);
    await waitFor(() => expect(mockNavigate).toHaveBeenCalledTimes(1));
    expect(orders()).toHaveLength(1);
  });

  it('shows new prices, keeps the details and asks again', async () => {
    answers.push(() => {
      items = items.map((i) => ({ ...i, price: 12, originalPrice: 12 }));
      return [409, { code: 'basket-price-changed', productIds: [LAMP] }];
    });
    await openPage();
    await fillAddress();
    await user.click(button());

    expect(
      await screen.findByText('Prices in your cart have changed')
    ).toBeTruthy();
    expect(screen.getByText(/The total is now \$48\.00\./)).toBeTruthy();
    expect(field('Address').value).toBe(' 1 Main Street ');
    expect(orders()).toHaveLength(1);

    await user.click(button());
    await waitFor(() => expect(mockNavigate).toHaveBeenCalled());
    expect(orders()).toHaveLength(2);
  });

  it('does not take an order while the new prices are unknown', async () => {
    answers.push(() => {
      api.onGet(/GetBasket\/s1$/).reply(500);
      return [409, { code: 'basket-price-changed' }];
    });
    await openPage();
    await fillAddress();
    await user.click(button());

    expect(
      await screen.findByText(/couldn't load your cart again/)
    ).toBeTruthy();
    expect(button().disabled).toBe(true);

    api.onGet(/GetBasket\/s1$/).reply(200, { userName: 's1', items });
    await user.click(screen.getByRole('button', { name: 'Try again' }));
    await waitFor(() => expect(button().disabled).toBe(false));
  });

  it('names all products that are gone and removes them together', async () => {
    items.push(item('p3', 'Desk', 7));
    // The API sends the ids in lower case.
    answers.push(() => [
      409,
      {
        code: 'product-unavailable',
        productIds: [LAMP.toLowerCase(), 'p2'],
      },
    ]);
    await openPage();
    await fillAddress();
    await user.click(button());

    expect(
      await screen.findByText('No longer available: Lamp, Chair')
    ).toBeTruthy();
    await user.click(screen.getByRole('button', { name: 'Remove from cart' }));
    await waitFor(() => expect(items.map((i) => i.productId)).toEqual(['p3']));
    expect(
      api.history.post.filter(({ url }) => /CreateBasket/.test(url ?? ''))
    ).toHaveLength(1);
    await waitFor(() =>
      expect(screen.queryByText(/No longer available/)).toBeNull()
    );
    expect(field('Address').value).toBe(' 1 Main Street ');
  });

  it.each([
    [503, { code: 'prices-not-available' }, "We can't check the prices"],
    [429, 'Quota exceeded', 'Please wait a few seconds'],
    [409, {}, 'Your cart has changed'],
    [400, { code: 'too-many-products' }, 'You can order 50 different products'],
    [400, { code: 'quantity-not-allowed' }, 'You can order from 1 to 100'],
    [504, {}, "We don't know if your order was placed"],
  ])(
    'explains a %i and lets the customer try again',
    async (code, body, text) => {
      answers.push(() => [code, body]);
      await openPage();
      await fillAddress();
      await user.click(button());

      expect(await screen.findByText(new RegExp(text))).toBeTruthy();
      await waitFor(() => expect(button().disabled).toBe(false));
      expect(field('Address').value).toBe(' 1 Main Street ');
      expect(mockNavigate).not.toHaveBeenCalled();
    }
  );

  it('orders nothing that the customer did not see', async () => {
    await openPage();
    await fillAddress();
    // Another tab adds a product.
    items = [...items, item('p3', 'Desk', 7)];
    await user.click(button());

    expect(await screen.findByText('Your cart has changed')).toBeTruthy();
    expect(screen.getByText(/The total is now \$44\.00\./)).toBeTruthy();
    expect(orders()).toHaveLength(0);

    await user.click(button());
    await waitFor(() => expect(mockNavigate).toHaveBeenCalled());
    expect(orders()).toHaveLength(1);
  });

  it('says so when another tab has ordered the cart', async () => {
    await openPage();
    await fillAddress();
    items = [];
    await user.click(button());

    expect(await screen.findByText('Your cart is empty now')).toBeTruthy();
    expect(orders()).toHaveLength(0);
  });

  it('orders nothing when it cannot check the cart', async () => {
    await openPage();
    await fillAddress();
    api.onGet(/GetBasket\/s1$/).reply(500);
    await user.click(button());

    expect(await screen.findByText("We couldn't check your cart")).toBeTruthy();
    expect(orders()).toHaveLength(0);
  });

  it('waits for a save of the store or another tab', async () => {
    let finishSave: () => void = () => undefined;
    let last: Promise<unknown> = Promise.resolve();
    const names: string[] = [];
    const locks = {
      request: (name: string, _: unknown, run: () => Promise<unknown>) => {
        names.push(name);
        const next = last.then(run);
        last = next.catch(() => undefined);
        return next;
      },
    };
    Object.defineProperty(navigator, 'locks', {
      value: locks,
      configurable: true,
    });
    try {
      await openPage();
      await fillAddress();
      last = new Promise<void>((resolve) => (finishSave = resolve));
      await user.click(button());
      await new Promise((resolve) => setTimeout(resolve, 100));
      expect(orders()).toHaveLength(0);

      finishSave();
      await waitFor(() => expect(orders()).toHaveLength(1));
      // The store uses the same name.
      expect(new Set(names)).toEqual(new Set(['ecommerce:basket']));
    } finally {
      Reflect.deleteProperty(navigator, 'locks');
    }
  });

  it('saves only products and quantities, on top of the saved cart', async () => {
    await openPage();
    items = [...items, item('p3', 'Desk', 7)];
    await user.click(screen.getByLabelText('Increase quantity of Lamp'));

    await waitFor(() => expect(items[0].quantity).toBe(3));
    const saves = api.history.post.filter(({ url }) =>
      /CreateBasket/.test(url ?? '')
    );
    expect(saves.map(({ data }) => JSON.parse(data))).toEqual([
      {
        UserName: 's1',
        Items: [
          { ProductId: LAMP, Quantity: 3 },
          { ProductId: 'p2', Quantity: 2 },
          { ProductId: 'p3', Quantity: 2 },
        ],
      },
    ]);
  });

  it('saves nothing when it cannot load the saved cart', async () => {
    await openPage();
    api.onGet(/GetBasket\/s1$/).reply(500);
    await user.click(screen.getByLabelText('Increase quantity of Lamp'));

    expect(
      await screen.findByText("We couldn't change your cart")
    ).toBeTruthy();
    expect(
      api.history.post.filter(({ url }) => /CreateBasket/.test(url ?? ''))
    ).toHaveLength(0);
  });

  it('keeps the quantity from 1 to 100', async () => {
    items[0].quantity = 99;
    items[1].quantity = 1;
    await openPage();
    const quantity = field('Quantity of Lamp');
    const more = screen.getByLabelText('Increase quantity of Lamp');
    const less = screen.getByLabelText('Decrease quantity of Chair');
    expect((less as HTMLButtonElement).disabled).toBe(true);

    await user.click(more);
    expect(quantity.value).toBe('100');
    expect((more as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(quantity, { target: { value: '250' } });
    fireEvent.blur(quantity);
    expect(quantity.value).toBe('100');
    await waitFor(() => expect(items[0].quantity).toBe(100));
  });

  it('takes no order before a new quantity is saved', async () => {
    await openPage();
    await fillAddress();
    await user.click(screen.getByLabelText('Increase quantity of Lamp'));
    expect(button().disabled).toBe(true);
    fireEvent.submit(field('Address').form as HTMLFormElement);

    await waitFor(() => expect(items[0].quantity).toBe(3));
    await waitFor(() => expect(button().disabled).toBe(false));
    expect(orders()).toHaveLength(0);
  });

  it('goes back to the saved quantity when the API rejects a change', async () => {
    api.onPost(/CreateBasket$/).reply(503, { code: 'prices-not-available' });
    await openPage();
    await user.click(screen.getByLabelText('Increase quantity of Lamp'));

    expect(await screen.findByText(/We can't check the prices/)).toBeTruthy();
    expect(field('Quantity of Lamp').value).toBe('2');
  });
});
