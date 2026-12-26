import { createApiFactory } from '../factory/createApiFactory';
import { RequestParamsRequired } from '../types';
import { axiosClient } from '../httpClient';
import { API_CONFIG } from '../../config';

import {
  getBasketInput,
  GetBasketInput,
  AddToCartInput,
  UpdateBasketItemInput,
  RemoveBasketItemInput,
  CheckoutInput,
} from './input';
import { basketMapper } from './mappers';
import {
  BasketResponse,
  basketResponseSchema,
  Basket,
  BasketItem,
} from './schemas';

export const apiFactory = createApiFactory('/Basket', { version: '' });

export async function getBasket(
  request?: RequestParamsRequired<GetBasketInput>
) {
  return apiFactory<BasketResponse>('GET', `/GetBasket/:userName`, request, {
    transformer: basketMapper.toDto,
    paramsSchema: getBasketInput,
    responseSchema: basketResponseSchema,
    useMock: request?.params?.useMock ?? false,
  });
}

export async function addToCart(request: {
  payload: AddToCartInput;
  params?: { useMock?: boolean };
}) {
  return apiFactory<BasketResponse>('POST', '/CreateBasket', request, {
    transformer: basketMapper.toDto,
    responseSchema: basketResponseSchema,
    useMock: request?.params?.useMock ?? false,
  });
}

/** The id that the API puts in an error can have other letter cases. */
export function isSameProduct(a: string, b: string): boolean {
  return a.toLowerCase() === b.toLowerCase();
}

/**
 * A save replaces the whole basket, so a change starts from the saved one.
 * When that cannot be loaded, this fails and saves nothing.
 */
async function loadItems(userName: string): Promise<BasketItem[]> {
  const basket = await getBasket({ params: { userName } });
  return (basket as Basket).items;
}

export async function updateBasketItem(request: {
  payload: UpdateBasketItemInput & { userName: string };
}) {
  const { userName, productId, quantity } = request.payload;
  const items = await loadItems(userName);
  return saveBasket(
    userName,
    items.map((item) =>
      item.productId === productId ? { ...item, quantity } : item
    )
  );
}

/**
 * Removes the products with one request. The API does not save a basket that
 * still has a product that is gone, so one at a time does not work for two.
 */
export async function removeBasketItems(request: {
  payload: RemoveBasketItemInput & { userName: string };
}) {
  const { userName, productIds } = request.payload;
  const items = await loadItems(userName);
  return saveBasket(
    userName,
    items.filter(
      (item) => !productIds.some((id) => isSameProduct(id, item.productId))
    )
  );
}

async function saveBasket(
  userName: string,
  items: BasketItem[]
): Promise<{ data: Basket } | null> {
  const command: AddToCartInput = {
    UserName: userName,
    Items: items.map((item) => ({
      ProductId: item.productId,
      Quantity: item.quantity,
    })),
  };

  const response = await apiFactory<BasketResponse>(
    'POST',
    '/CreateBasket',
    {
      payload: command,
      params: { useMock: false },
    },
    {
      transformer: basketMapper.toDto,
      responseSchema: basketResponseSchema,
    }
  );

  if (!response) {
    return null;
  }

  const basketData: Basket = {
    ...(response as Basket),
    items: (response as Basket).items || [],
  };

  return { data: basketData };
}

/** This app stopped the checkout. The API did not get an order. */
export class CheckoutStoppedError extends Error {
  constructor(
    readonly code: 'basket-not-loaded' | 'basket-changed' | 'basket-empty'
  ) {
    super(code);
  }
}

const toComparable = (items: BasketItem[]) =>
  JSON.stringify(
    items
      .map(({ productId, quantity, price }) => [productId, quantity, price])
      .sort()
  );

/**
 * The API orders what it has saved. Another tab or the store can have changed
 * that, so nothing is ordered unless it is what the customer saw.
 */
export async function checkout(request: {
  payload: CheckoutInput;
  userName: string;
  seenItems: BasketItem[];
}): Promise<void> {
  const items = await loadItems(request.userName).catch(() => {
    throw new CheckoutStoppedError('basket-not-loaded');
  });
  if (toComparable(items) !== toComparable(request.seenItems)) {
    throw new CheckoutStoppedError(
      items.length === 0 ? 'basket-empty' : 'basket-changed'
    );
  }
  await axiosClient.post(API_CONFIG.BASKET.CHECKOUT, request.payload);
}
