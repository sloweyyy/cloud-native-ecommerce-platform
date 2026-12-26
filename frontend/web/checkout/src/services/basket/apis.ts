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

export async function updateBasketItem(request: {
  payload: UpdateBasketItemInput & { userName: string };
  currentBasket?: Basket | null;
}) {
  const { userName, productId, quantity } = request.payload;
  const items = request.currentBasket?.items ?? [];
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
  currentBasket?: Basket | null;
}) {
  const { userName, productIds } = request.payload;
  const items = request.currentBasket?.items ?? [];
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
  // An API before the price check in Basket takes names and prices from here.
  // A newer one reads only ProductId and Quantity.
  const command: AddToCartInput = {
    UserName: userName,
    Items: items.map((item) => ({
      Quantity: item.quantity,
      Price: item.price,
      OriginalPrice: item.originalPrice,
      DiscountAmount: item.discountAmount,
      ProductId: item.productId,
      ImageFile: item.imageFile || undefined,
      ProductName: item.productName,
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

export async function checkout(input: CheckoutInput): Promise<void> {
  await axiosClient.post(API_CONFIG.BASKET.CHECKOUT, input);
}
